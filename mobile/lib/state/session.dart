import 'dart:async';
import 'dart:convert';

import 'package:flutter/material.dart';
import 'package:flutter_secure_storage/flutter_secure_storage.dart';
import 'package:shared_preferences/shared_preferences.dart';

import '../api/owner_api.dart';
import '../config.dart' as config;
import '../crypto/change_seal.dart';
import '../crypto/login_key.dart';
import '../crypto/shop_key.dart';
import 'permissions.dart';

/// Where the sign-in token lives. The real one is the phone's secure storage (Keychain / Keystore); tests use memory.
abstract class TokenStore {
  Future<String?> read();
  Future<void> write(String? token);
}

class SecureTokenStore implements TokenStore {
  const SecureTokenStore();
  static const _key = 'owner_token';
  static const _storage = FlutterSecureStorage();

  @override
  Future<String?> read() => _storage.read(key: _key);

  @override
  Future<void> write(String? token) =>
      token == null ? _storage.delete(key: _key) : _storage.write(key: _key, value: token);
}

class MemoryTokenStore implements TokenStore {
  String? value;
  @override
  Future<String?> read() async => value;
  @override
  Future<void> write(String? token) async => value = token;
}

typedef ApiFactory = OwnerApi Function(String baseUrl, String? token);

/// Who is signed in, in which language. The cloud is always [config.cloudUrl]. Screens listen to it and rebuild.
class Session extends ChangeNotifier {
  Session({required this._prefs, required this._tokens, ApiFactory? apiFactory, this.loginIterations = LoginKey.defaultIterations})
      : _apiFactory = apiFactory ?? ((url, token) => HttpOwnerApi(baseUrl: url, token: token));

  /// How hard [switchToPasswordUnlock] stretches the password: what the shop PC uses. Tests pass the minimum.
  final int loginIterations;

  static const _langKey = 'language';
  static const _nameKey = 'display_name';
  static const _clientKey = 'client_name';
  static const _permKey = 'permissions';
  static const _roleKey = 'role';
  static const _unlockKey = 'unlock_with_password';
  static const _signInKey = 'sign_in_name';

  /// Read by the background check too (`runWatch`), so it looks at the branch the owner last chose.
  static const adminKey = 'is_admin';
  static const branchKey = 'branch';
  static const _branchesKey = 'branches';

  final SharedPreferences _prefs;
  final TokenStore _tokens;
  final ApiFactory _apiFactory;

  String? _token;
  OwnerApi? _api;
  OwnerApi? _branchApi;
  String? _branchApiFor;

  String get displayName => _prefs.getString(_nameKey) ?? '';
  String get clientName => _prefs.getString(_clientKey) ?? '';

  /// What this login may do. A phone signed in before roles existed keeps everything (the cloud still decides what it will serve).
  int get permissions => _prefs.getInt(_permKey) ?? Perm.all;
  String get role => _prefs.getString(_roleKey) ?? 'owner';

  /// The login's password also opens the shop's data (made on the shop PC), so a locked phone asks for the password, not the code.
  bool get unlocksWithPassword => _prefs.getBool(_unlockKey) ?? false;

  /// What the owner typed to sign in, kept so unlocking again only asks for the password.
  String get signInName => _prefs.getString(_signInKey) ?? '';

  /// Sees every branch (a branch login, or an owner with one shop, sees only its own).
  bool get isAdmin => _prefs.getBool(adminKey) ?? false;

  /// The branches this login may open, first branch first. Empty from an older cloud.
  List<Branch> get branches {
    final saved = _prefs.getString(_branchesKey);
    if (saved == null) return const [];
    try {
      return [for (final b in jsonDecode(saved) as List) Branch.fromJson(b as Map<String, dynamic>)];
    } catch (_) {
      return const [];
    }
  }

  /// An admin with more than one branch: the app offers the branch picker and "All branches".
  bool get multiBranch => isAdmin && branches.length > 1;

  /// The branch an admin is looking at; null for anyone else (the cloud then answers about the login's own branch).
  String? get branchId => isAdmin ? _prefs.getString(branchKey) : null;

  /// The branch being looked at, for its name.
  Branch? get branch {
    final id = branchId;
    for (final b in branches) {
      if (b.id == id) return b;
    }
    return null;
  }

  /// Moves an admin to another branch. [ShopData] hears it and opens that branch's own copy with its own key.
  Future<void> switchBranch(String id) async {
    if (!isAdmin || id == branchId || !branches.any((b) => b.id == id)) return;
    await _prefs.setString(branchKey, id);
    notifyListeners();
  }

  /// An admin's password, stretched, in memory only (gone on restart and sign-out): locks the key of a branch added with its code.
  LoginKey? _adminLogin;

  /// Keys opened at the last sign-in, branch id -> key ('' for a login with one shop), handed over once to [ShopData].
  Map<String, ShopKey> _freshKeys = const {};

  /// The password of a console-made login, kept in memory only, from sign-in until the recovery code opens the data: then it locks
  /// the key with it so this login needs only the password next time ([switchToPasswordUnlock]). Gone on restart and sign-out.
  String? _pendingPassword;

  /// The keys opened at the last sign-in, handed over once (to [ShopData], which keeps them). Empty afterwards.
  Map<String, ShopKey> takeFreshKeys() {
    final keys = _freshKeys;
    _freshKeys = const {};
    return keys;
  }

  /// Whether this login may [permission] (a `Perm` bit).
  bool can(int permission) => permissions & permission == permission;
  bool get signedIn => _token != null && _api != null;

  /// The api to use while signed in, about the branch being looked at. Only call after checking [signedIn].
  OwnerApi get api {
    final id = branchId;
    if (_branchApi == null || _branchApiFor != id) {
      _branchApi = _api!.forBranch(id);
      _branchApiFor = id;
    }
    return _branchApi!;
  }

  /// The api about one branch, for "All branches", which reads each branch with its own key.
  OwnerApi apiFor(String branchId) => _api!.forBranch(branchId);

  Locale get locale => Locale(_prefs.getString(_langKey) ?? 'en');

  /// Picks up where the owner left off: a saved sign-in is used again without asking.
  Future<void> restore() async {
    _token = await _tokens.read();
    if (_token != null) {
      _api = _apiFactory(config.cloudUrl, _token);
    } else {
      _token = null;
    }
    notifyListeners();
  }

  Future<void> signIn({required String email, required String password}) async {
    final result = await _apiFactory(config.cloudUrl, null).signIn(email.trim(), password);
    await _tokens.write(result.token);
    await _prefs.setString(_nameKey, result.displayName);
    await _prefs.setString(_clientKey, result.clientName);
    await _prefs.setInt(_permKey, result.permissions);
    await _prefs.setString(_roleKey, result.role);
    await _prefs.setBool(_unlockKey, result.unlocksWithPassword);
    await _prefs.setString(_signInKey, email.trim());
    await _prefs.setBool(adminKey, result.isAdmin);
    await _prefs.setString(_branchesKey, jsonEncode([for (final b in result.branches) b.toJson()]));
    if (result.isAdmin) {
      // The branch looked at before, if still there; else the first this admin can open; else the first.
      final ids = [for (final b in result.branches) b.id];
      final before = _prefs.getString(branchKey);
      final keyed = ids.where(result.keys.containsKey);
      final chosen = ids.contains(before) ? before : (keyed.isNotEmpty ? keyed.first : (ids.isEmpty ? null : ids.first));
      if (chosen == null) {
        await _prefs.remove(branchKey);
      } else {
        await _prefs.setString(branchKey, chosen);
      }
    }
    _token = result.token;
    _api = _apiFactory(config.cloudUrl, result.token);
    _branchApi = null;
    _adminLogin = result.login;
    _freshKeys = result.isAdmin ? Map.of(result.keys) : {if (result.key != null) '': result.key!};
    _pendingPassword = result.unlocksWithPassword ? null : password;
    notifyListeners();
  }

  /// After the recovery code opened the shop's real data with [key]: locks it with the password typed at sign-in and gives it to
  /// the cloud, so this login opens the data with its password from now on. Best effort: true when it worked; otherwise the
  /// recovery code keeps working as before.
  Future<bool> switchToPasswordUnlock(ShopKey key) async {
    final password = _pendingPassword;
    final api = _api;
    if (password == null || api == null || unlocksWithPassword) return false;
    try {
      final locked = await LoginKey.lock(key, password, iterations: loginIterations);
      await this.api.switchToPasswordUnlock(password, locked); // an admin's is about the branch it just opened
      _adminLogin = isAdmin ? locked.login : null;
    } on ApiException catch (e) {
      if (e.code == 'already_password') {
        await _prefs.setBool(_unlockKey, true);
        _pendingPassword = null;
        notifyListeners();
        return true;
      }
      return false;
    } catch (_) {
      return false; // offline, or an older cloud without the endpoint: try again after the next sign-in
    }
    _pendingPassword = null;
    await _prefs.setBool(_unlockKey, true);
    notifyListeners();
    return true;
  }

  /// An admin opened the branch it is looking at with that branch's recovery code: lock the key with its password and leave it with
  /// the cloud, so its next sign-in, here or on the website, opens this branch too. Needs the password from this sign-in, in memory
  /// ([addBranchKeyWith] takes it typed). Best effort: false when it could not; the key stays on this phone either way.
  Future<bool> addBranchKey(ShopKey key) async {
    final login = _adminLogin;
    final id = branchId;
    if (!isAdmin || !unlocksWithPassword || login == null || id == null || _api == null) return false;
    try {
      await _api!.putBranchKey(id, await login.lockKey(key));
      return true;
    } catch (_) {
      return false;
    }
  }

  /// [addBranchKey] after a restart, with the password typed again: a fresh sign-in checks it with the cloud first.
  Future<bool> addBranchKeyWith(ShopKey key, String password) async {
    await unlockWithPassword(password);
    return addBranchKey(key);
  }

  /// Whether [addBranchKey] can work without asking for the password.
  bool get canAddBranchKey => isAdmin && unlocksWithPassword && _adminLogin != null;

  /// Opens the shop's data again after the owner locked it, with the password. Signs in again, so the cloud checks the password and
  /// hands the locked key back; nothing that could be guessed against offline is kept on the phone.
  Future<void> unlockWithPassword(String password) async {
    final previous = _api;
    await signIn(email: signInName, password: password);
    try {
      await previous?.signOut(); // the sign-in it replaces
    } catch (_) {
      // it expires by itself
    }
  }

  Future<void> signOut() async {
    try {
      await _api?.signOut();
    } catch (_) {
      // Signing out must work with no signal; the token also expires by itself.
    }
    await _forget();
  }

  /// The cloud no longer accepts the token (signed out elsewhere, expired): go back to the sign-in screen.
  Future<void> handleUnauthorized() => _forget();

  Future<void> _forget() async {
    _pendingPassword = null;
    _adminLogin = null;
    _freshKeys = const {};
    _branchApi = null;
    await _tokens.write(null);
    _token = null;
    _api = null;
    notifyListeners();
  }

  Future<void> setLanguage(String code) async {
    await _prefs.setString(_langKey, code);
    notifyListeners();
  }
}

/// The owner's changes and their progress. Polls while the app is open so "Waiting for shop" turns into "Done" by itself.
class ChangesController extends ChangeNotifier {
  ChangesController(this._session, {this.keyOf});

  /// Where to get the shop key from when a change comes back sealed. Null in places that never see sealed changes.
  final ShopKey? Function()? keyOf;

  final Session _session;
  Timer? _timer;
  List<Change> items = const [];
  bool loading = false;
  Object? error;

  int get pending => items.where((c) => c.status.isPending).length;
  int get needFixing => items.where((c) => c.status == ChangeStatus.rejected).length;

  void start() {
    _timer ??= Timer.periodic(const Duration(seconds: 6), (_) => refresh());
    refresh();
  }

  void stop() {
    _timer?.cancel();
    _timer = null;
  }

  void reset() {
    items = const [];
    error = null;
  }

  Future<void> refresh() async {
    if (!_session.signedIn || loading) return;
    loading = true;
    try {
      final fetched = await _session.api.changes();
      final key = keyOf?.call();
      items = [for (final c in fetched) await ChangeSeal.open(key, c)];
      error = null;
    } on ApiException catch (e) {
      error = e;
      if (e.isUnauthorized) await _session.handleUnauthorized();
    } catch (e) {
      error = e;
    } finally {
      loading = false;
      notifyListeners();
    }
  }

  Future<void> discard(Change change) async {
    try {
      await _session.api.discard(change.id);
    } finally {
      await refresh();
    }
  }

  @override
  void dispose() {
    stop();
    super.dispose();
  }
}
