import 'dart:convert';

import 'package:flutter_test/flutter_test.dart';
import 'package:nexpos_owner/api/owner_api.dart';
import 'package:nexpos_owner/crypto/login_key.dart';
import 'package:nexpos_owner/crypto/shop_key.dart';

import 'vectors.dart';

/// Stands in for the cloud: records what the app sends and answers like the real owner API would.
class FakeApi implements OwnerApi {
  /// What the shop PC read after opening each sealed change: kind, body, idempotency key.
  final List<(ChangeKind, Map<String, dynamic>, String)> sent = [];

  /// What actually crossed the wire (the sealed bodies), to prove the cloud never sees plain text.
  final List<Map<String, dynamic>> wire = [];
  ShopKey shopKey = ShopKey.parseRecoveryCode(shopRecoveryCode)!;

  /// An admin of a client with branches: each branch is a fake of its own (its own rows and key), reached with [forBranch].
  bool isAdmin = false;
  final List<Branch> branchList = [];
  final Map<String, FakeApi> branchApis = {};

  /// The branches whose key the admin left with the cloud: they come back opened at sign-in.
  final Set<String> keyedBranches = {};

  /// Which branch each call asked about (null: none named).
  final List<String?> branchesAsked = [];
  final List<({String branch, String wrappedKey})> keysPut = [];

  /// The admin's stretched password, handed back at sign-in like the real api does after a proof sign-in.
  LoginKey? adminLogin;

  /// Seals [row] the way the shop PC does, into this fake's cloud copy of [table].
  Future<void> put(String table, int id, Map<String, dynamic> row) async {
    final payload = await shopKey.seal(table, '$id', utf8.encode(jsonEncode(row)));
    (cloudRows[table] ??= []).removeWhere((r) => r.id == id);
    cloudRows[table]!.add((id: id, payload: payload));
  }
  final List<Change> stored = [];
  Object? submitError;
  Object? rowsError;
  bool signInFails = false;

  /// The login was made on the shop PC: signing in opens the shop key with the password (the real work is in `HttpOwnerApi`).
  bool passwordUnlocks = false;

  /// When set, only this password signs in.
  String? rightPassword;
  int signIns = 0;

  /// What the cloud says this login may do at sign-in (63 = everything) and the tables it refuses with 403, like the real cloud.
  int permissions = 63;
  String role = 'owner';
  final Set<String> forbiddenTables = {};
  final List<String> tablesAsked = [];

  /// Ciphertext the "cloud" holds, by table. Served in pages so the app's paging is exercised.
  final Map<String, List<({int id, String payload})>> cloudRows = {};
  int rowRequests = 0;
  DateTime? asOf = DateTime.now();

  /// The shop's licence plan the cloud reports with every page (null: an older cloud or shop PC).
  String? shopPlan;

  @override
  Future<SignedIn> signIn(String email, String password) async {
    signIns++;
    if (signInFails || (rightPassword != null && password != rightPassword)) {
      throw ApiException(401, 'invalid_credentials', 'The sign-in name or password is not right.');
    }
    return SignedIn(
      token: 'nxo_test',
      displayName: 'Layla',
      clientName: 'Al-Amal Market',
      siteName: 'Main till',
      permissions: permissions,
      role: role,
      unlocksWithPassword: passwordUnlocks,
      key: passwordUnlocks && !isAdmin ? shopKey : null,
      isAdmin: isAdmin,
      branches: List.of(branchList),
      keys: isAdmin && passwordUnlocks ? {for (final id in keyedBranches) id: branchApis[id]!.shopKey} : const {},
      login: isAdmin ? adminLogin : null,
    );
  }

  @override
  OwnerApi forBranch(String? branchId) {
    branchesAsked.add(branchId);
    return branchId == null ? this : (branchApis[branchId] ?? this);
  }

  @override
  Future<List<Branch>> branches() async => List.of(branchList);

  @override
  Future<void> putBranchKey(String branchId, String wrappedKey) async => keysPut.add((branch: branchId, wrappedKey: wrappedKey));

  @override
  Future<RowPage> newestRows(String table, {int? before, int limit = 1000}) async {
    rowRequests++;
    tablesAsked.add(table);
    if (forbiddenTables.contains(table)) throw ApiException(403, 'forbidden', 'This login is not allowed to see that.');
    final all = [...(cloudRows[table] ?? const <({int id, String payload})>[])]..sort((a, b) => b.id.compareTo(a.id));
    final below = [for (final r in all) if (before == null || r.id < before) r];
    final page = below.take(limit).toList();
    return RowPage(
      rows: page,
      nextCursor: null,
      hasMore: below.length > page.length,
      asOf: asOf,
      shopPlan: shopPlan,
      nextBefore: page.isEmpty ? before : page.last.id,
    );
  }

  @override
  Future<void> signOut() async {}

  /// What [switchToPasswordUnlock] received, in order.
  final List<({String password, LockedLogin locked})> switched = [];

  /// Set to make [switchToPasswordUnlock] fail the way an older cloud would.
  ApiException? switchError;

  @override
  Future<void> switchToPasswordUnlock(String password, LockedLogin locked) async {
    switched.add((password: password, locked: locked));
    if (switchError != null) throw switchError!;
    passwordUnlocks = true;
  }

  @override
  Future<RowPage> rows(String table, {String? cursor, int limit = 500}) async {
    rowRequests++;
    tablesAsked.add(table);
    if (forbiddenTables.contains(table)) throw ApiException(403, 'forbidden', 'This login is not allowed to see that.');
    if (rowsError != null) throw rowsError!;
    final all = cloudRows[table] ?? const [];
    final from = cursor == null ? 0 : int.parse(cursor);
    final page = all.skip(from).take(limit).toList();
    final next = from + page.length;
    return RowPage(rows: page, nextCursor: '$next', hasMore: next < all.length, asOf: asOf, shopPlan: shopPlan);
  }

  @override
  Future<List<int>> rowIds(String table) async => [for (final r in cloudRows[table] ?? const []) r.id];

  @override
  Future<Change> submit(ChangeKind kind, Map<String, dynamic> body, String idempotencyKey) async {
    if (submitError != null) throw submitError!;
    wire.add(body);
    // What the shop PC does: open the sealed change with the shop key and check it carries the key it was sent under.
    final opened = jsonDecode(utf8.decode(await shopKey.open('command', kind.type, body['enc'] as String))) as Map<String, dynamic>;
    expect(opened['k'], idempotencyKey);
    sent.add((kind, (opened['body'] as Map).cast<String, dynamic>(), idempotencyKey));
    final change = Change(
      id: 'c${stored.length}',
      type: kind.type,
      status: ChangeStatus.queued,
      createdAt: DateTime.now(),
      payload: body,
    );
    stored.insert(0, change);
    return change;
  }

  @override
  Future<List<Change>> changes() async => List.of(stored);

  @override
  Future<Change> discard(String id) async => stored.firstWhere((c) => c.id == id);
}
