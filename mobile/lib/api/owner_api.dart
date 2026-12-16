import 'dart:async';
import 'dart:convert';

import 'package:http/http.dart' as http;

import '../crypto/login_key.dart';
import '../crypto/shop_key.dart';

/// The cloud said no. [code] is stable and machine-readable (`unauthorized`, `subscription_inactive`...), [message] is for a person.
class ApiException implements Exception {
  ApiException(this.status, this.code, this.message);

  final int status;
  final String code;
  final String message;

  bool get isUnauthorized => status == 401;

  @override
  String toString() => 'ApiException($status, $code, $message)';
}

/// Could not reach the cloud at all (no signal, wrong address, timeout).
class OfflineException implements Exception {
  OfflineException([this.detail]);
  final String? detail;
  @override
  String toString() => 'OfflineException($detail)';
}

/// The kinds of change the phone can ask the shop PC to make. [route] is the owner-API path; the cloud turns it into a command.
enum ChangeKind {
  customer('customers', 'customer.create'),
  supplier('suppliers', 'supplier.create'),
  product('products', 'product.create'),
  productEdit('product-edits', 'product.update'),
  stock('stock-changes', 'stock.adjust');

  const ChangeKind(this.route, this.type);
  final String route;

  /// The command's name on the shop PC. It is also what the sealed request is bound to.
  final String type;

  static ChangeKind? fromType(String type) {
    for (final kind in values) {
      if (kind.type == type) return kind;
    }
    return null;
  }
}

enum ChangeStatus {
  queued,
  delivered,
  applied,
  rejected,
  discarded;

  static ChangeStatus parse(String value) =>
      ChangeStatus.values.firstWhere((s) => s.name == value, orElse: () => ChangeStatus.queued);

  /// Still on its way to the shop; the owner can expect it to finish by itself.
  bool get isPending => this == queued || this == delivered;
}

/// One change the owner asked for and what became of it.
class Change {
  Change({
    required this.id,
    required this.type,
    required this.status,
    required this.createdAt,
    required this.payload,
    this.completedAt,
    this.code,
    this.message,
    this.data,
    this.hidden = false,
  });

  /// A copy with some fields replaced (used to show a change with its sealed request and answer opened).
  Change copyWith({Map<String, dynamic>? payload, String? message, Map<String, dynamic>? data}) => Change(
        id: id,
        type: type,
        status: status,
        createdAt: createdAt,
        completedAt: completedAt,
        code: code,
        message: message ?? this.message,
        data: data,
        payload: payload ?? this.payload,
      );

  /// The same change, marked as one this phone cannot read (it is locked, or the key does not open it).
  Change withHidden() => Change(
        id: id,
        type: type,
        status: status,
        createdAt: createdAt,
        completedAt: completedAt,
        code: code,
        message: message,
        data: null,
        payload: const {},
        hidden: true,
      );

  factory Change.fromJson(Map<String, dynamic> json) => Change(
        id: json['id'] as String,
        type: json['type'] as String,
        status: ChangeStatus.parse(json['status'] as String),
        createdAt: DateTime.parse(json['createdAtUtc'] as String),
        completedAt: json['completedAtUtc'] == null ? null : DateTime.parse(json['completedAtUtc'] as String),
        code: json['code'] as String?,
        message: json['message'] as String?,
        data: json['data'] as Map<String, dynamic>?,
        payload: (json['payload'] as Map<String, dynamic>?) ?? const {},
      );

  final String id;
  final String type;
  final ChangeStatus status;
  final DateTime createdAt;
  final DateTime? completedAt;
  final String? code;
  final String? message;
  final Map<String, dynamic>? data;
  final Map<String, dynamic> payload;

  /// True when the request and answer are sealed and this phone could not open them.
  final bool hidden;

  ChangeKind? get kind => ChangeKind.fromType(type);

  /// The product an edit or a stock change is about.
  int? get productId => (payload['productId'] as num?)?.toInt();

  /// What to call it in a list: the name the owner typed.
  String get title {
    final p = payload;
    final name = p['name'] ?? '${p['firstName'] ?? ''} ${p['lastName'] ?? ''}'.trim();
    return (name as Object?).toString();
  }

  /// Field -> raw messages, when the shop refused particular values.
  Map<String, List<String>> get fieldErrors {
    final errors = data?['errors'];
    if (errors is! Map) return const {};
    return {
      for (final e in errors.entries)
        e.key.toString(): [for (final m in (e.value as List)) m.toString()],
    };
  }
}

class Option {
  Option(this.id, this.name);
  final int id;
  final String name;
}

class CurrencyOption {
  CurrencyOption(this.id, this.code, this.notation, this.isDefault);
  final int id;
  final String code;
  final String notation;
  final bool isDefault;
}

/// One page of encrypted rows. [payload]s are ciphertext: only the shop's key opens them.
class RowPage {
  RowPage({required this.rows, required this.nextCursor, required this.hasMore, this.asOf, this.shopPlan, this.nextBefore});

  factory RowPage.fromJson(Map<String, dynamic> json) => RowPage(
        rows: [
          for (final r in json['rows'] as List)
            (id: ((r as Map<String, dynamic>)['id'] as num).toInt(), payload: r['payload'] as String),
        ],
        nextCursor: json['nextCursor'] as String?,
        hasMore: json['hasMore'] as bool,
        asOf: json['asOfUtc'] == null ? null : DateTime.parse(json['asOfUtc'] as String),
        shopPlan: json['shopPlan'] as String?,
        nextBefore: (json['nextBefore'] as num?)?.toInt(),
      );

  final List<({int id, String payload})> rows;
  final String? nextCursor;
  final bool hasMore;

  /// When the shop PC last sent anything. A switched-off till leaves this behind, so screens show it.
  final DateTime? asOf;

  /// The shop's licence plan, `Basic` or `Pro`; null from a cloud or shop PC that does not report it yet.
  final String? shopPlan;

  /// For a newest-first page ([OwnerApi.newestRows]): ask with this as `before` for the next, older page.
  final int? nextBefore;
}

/// One branch of the client: its own shop PC, products, stock and key. An admin login may open every branch; a branch login only its own.
class Branch {
  const Branch({required this.id, required this.name, this.number = 1, this.code, this.lastSeen, this.wrappedKey});

  factory Branch.fromJson(Map<String, dynamic> json) => Branch(
        id: json['id'] as String,
        name: (json['name'] as String?) ?? '',
        number: (json['number'] as num?)?.toInt() ?? 1,
        code: json['code'] as String?,
        lastSeen: json['lastSeenAtUtc'] == null ? null : DateTime.tryParse(json['lastSeenAtUtc'] as String),
        wrappedKey: json['wrappedKey'] as String?,
      );

  /// What the phone keeps between starts. The locked key is never kept: it is opened at sign-in and dropped.
  Map<String, dynamic> toJson() => {'id': id, 'name': name, 'number': number, 'code': code, 'lastSeenAtUtc': lastSeen?.toIso8601String()};

  final String id;
  final String name;
  final int number;

  /// The two digits in front of its sale numbers ("01").
  final String? code;

  /// When its shop PC last reached the cloud.
  final DateTime? lastSeen;

  /// This admin's key for the branch, locked with its password; null when the admin has not added the branch yet.
  final String? wrappedKey;
}

/// The choices the forms need, built on the phone from the shop's categories, suppliers and currencies.
class Lookups {
  Lookups({required this.categories, required this.suppliers, required this.currencies, this.asOf});

  final List<Option> categories;
  final List<Option> suppliers;
  final List<CurrencyOption> currencies;
  final DateTime? asOf;

  int? get defaultCurrencyId {
    for (final c in currencies) {
      if (c.isDefault) return c.id;
    }
    return currencies.isEmpty ? null : currencies.first.id;
  }
}

class SignedIn {
  SignedIn({
    required this.token,
    required this.displayName,
    required this.clientName,
    this.siteName,
    this.permissions = 63,
    this.role = 'owner',
    this.unlocksWithPassword = false,
    this.key,
    this.isAdmin = false,
    this.branches = const [],
    this.keys = const {},
    this.login,
  });
  final String token;
  final String displayName;
  final String clientName;
  final String? siteName;

  /// What this login may do (see `Perm`). 63 is everything: an older cloud does not send it.
  final int permissions;
  final String role;

  /// The login was made on the shop PC: its password also opens the shop's data, so no recovery code is needed (see `LoginKey`).
  final bool unlocksWithPassword;

  /// The shop key, opened on this phone with the password. Null for a login that needs the recovery code.
  final ShopKey? key;

  /// Sees every branch of the client (a branch login sees only its own and gets no list of the others).
  final bool isAdmin;
  final List<Branch> branches;

  /// An admin's keys, branch id -> key, opened with the password. Branches it has not added yet are missing.
  final Map<String, ShopKey> keys;

  /// An admin's password, stretched, in memory only: it locks the key of a branch added later with its recovery code.
  final LoginKey? login;
}

/// Everything the app asks of the cloud. An interface so screens can be tested with a fake.
abstract class OwnerApi {
  Future<SignedIn> signIn(String email, String password);
  Future<void> signOut();

  /// The same login, asking about one branch (`X-Coduo-Branch`). Null: the login's own branch, or an admin's first.
  OwnerApi forBranch(String? branchId);

  /// The branches this login may open, with when each last reached the cloud.
  Future<List<Branch>> branches();

  /// Leaves an admin's key for [branchId], locked with its password, so its next sign-in anywhere opens that branch too.
  Future<void> putBranchKey(String branchId, String wrappedKey);

  /// One page of a table's rows, highest id first, below [before]: for tables that only grow (receipts and their lines).
  Future<RowPage> newestRows(String table, {int? before, int limit = 1000});

  /// Makes this signed-in login open the shop's data with its password from now on: [locked] is the shop key locked with
  /// [password], which the cloud checks against the login before keeping it.
  Future<void> switchToPasswordUnlock(String password, LockedLogin locked);

  /// One page of a table's encrypted rows after [cursor]. The cloud hands back ciphertext; [ShopKey] opens it on the phone.
  Future<RowPage> rows(String table, {String? cursor, int limit = 500});

  /// Every row id the cloud holds for [table], so rows the shop deleted can be dropped from the phone.
  Future<List<int>> rowIds(String table);

  /// Queues a change. [idempotencyKey] must be new for each change and reused when the same one is retried.
  Future<Change> submit(ChangeKind kind, Map<String, dynamic> body, String idempotencyKey);
  Future<List<Change>> changes();
  Future<Change> discard(String id);
}

class HttpOwnerApi implements OwnerApi {
  HttpOwnerApi({required String baseUrl, this.token, http.Client? client, this.branch})
      : _base = Uri.parse(baseUrl.endsWith('/') ? baseUrl : '$baseUrl/'),
        _http = client ?? http.Client();

  HttpOwnerApi._(this._base, this._http, this.token, this.branch);

  final Uri _base;
  final http.Client _http;
  final String? token;

  /// The branch this api asks about; null for the login's own (or an admin's first).
  final String? branch;

  static const _timeout = Duration(seconds: 20);

  Map<String, String> get _headers => {
        'Content-Type': 'application/json',
        'Accept': 'application/json',
        if (token != null) 'Authorization': 'Bearer $token',
        'X-Coduo-Branch': ?branch,
      };

  @override
  OwnerApi forBranch(String? branchId) => branchId == branch ? this : HttpOwnerApi._(_base, _http, token, branchId);

  @override
  Future<List<Branch>> branches() async {
    final json = await _send(() => _http.get(_uri('branches'), headers: _headers)) as Map<String, dynamic>;
    return [for (final b in (json['branches'] as List? ?? const [])) Branch.fromJson(b as Map<String, dynamic>)];
  }

  @override
  Future<void> putBranchKey(String branchId, String wrappedKey) async {
    await _send(() => _http.put(_uri('branches/${Uri.encodeComponent(branchId)}/key'), headers: _headers, body: jsonEncode({'wrappedKey': wrappedKey})));
  }

  @override
  Future<RowPage> newestRows(String table, {int? before, int limit = 1000}) async {
    final query = {'table': table, 'newest': 'true', 'limit': '$limit', 'before': ?before?.toString()};
    final json = await _send(() => _http.get(_uri('rows').replace(queryParameters: query), headers: _headers)) as Map<String, dynamic>;
    return RowPage.fromJson(json);
  }

  Uri _uri(String path) => _base.resolve('owner/v1/$path');

  Future<dynamic> _send(Future<http.Response> Function() call) async {
    final http.Response response;
    try {
      response = await call().timeout(_timeout);
    } on TimeoutException {
      throw OfflineException('timeout');
    } on http.ClientException catch (e) {
      throw OfflineException(e.message);
    } on Exception catch (e) {
      // SocketException and TLS failures: nothing reached the cloud.
      throw OfflineException(e.toString());
    }

    final text = utf8.decode(response.bodyBytes);
    if (response.statusCode >= 200 && response.statusCode < 300) {
      return text.isEmpty ? null : jsonDecode(text);
    }
    var code = 'http_${response.statusCode}';
    var message = 'The cloud answered ${response.statusCode}.';
    try {
      final body = jsonDecode(text) as Map<String, dynamic>;
      code = (body['code'] as String?) ?? code;
      message = (body['message'] as String?) ?? message;
    } catch (_) {
      // not JSON; keep the generic text
    }
    throw ApiException(response.statusCode, code, message);
  }

  /// Asks the cloud how this login wants the password (`auth/prelogin`). A login made on the shop PC gets a salt to stretch the
  /// password with: only the proof is sent, and the locked shop key that comes back is opened here. Any other login sends the
  /// password as before. A cloud too old to know prelogin is treated as the second kind.
  @override
  Future<SignedIn> signIn(String email, String password) async {
    // A cloud that predates prelogin does not answer with its JSON: a 404/405, or (with the old admin portal) a 302 to its
    // login page, or an HTML page. All of those mean "sign in the old way". Only a too-many-tries or server error stops here.
    Map<String, dynamic> pre = const {'kdf': 'none'};
    try {
      final answer = await _send(() => _http.post(_uri('auth/prelogin'), headers: _headers, body: jsonEncode({'email': email})));
      if (answer is Map<String, dynamic> && answer['kdf'] is String) pre = answer;
    } on ApiException catch (e) {
      if (e.status == 429 || e.status >= 500) rethrow;
    } on FormatException {
      // a 200 that is not JSON: an old cloud's fallback page
    }

    final kdf = pre['kdf'] as String? ?? 'none';
    LoginKey? derived;
    final Map<String, dynamic> body;
    if (kdf == LoginKey.kdf) {
      final iterations = (pre['iterations'] as num?)?.toInt() ?? 0;
      if (iterations < LoginKey.minIterations || iterations > LoginKey.maxIterations) {
        throw ApiException(0, 'bad_prelogin', 'The cloud asked for an unsafe sign-in, so nothing was sent.');
      }
      derived = await LoginKey.derive(password, pre['salt'] as String, iterations);
      body = {'email': email, 'proof': derived.proof};
    } else if (kdf == 'none') {
      body = {'email': email, 'password': password};
    } else {
      throw ApiException(0, 'update_app', 'Update the app to sign in with this login.');
    }

    final json = await _send(() => _http.post(_uri('auth/login'), headers: _headers, body: jsonEncode(body))) as Map<String, dynamic>;
    final isAdmin = json['isAdmin'] == true;
    final branches = [for (final b in (json['branches'] as List? ?? const [])) Branch.fromJson(b as Map<String, dynamic>)];
    final keys = <String, ShopKey>{};
    if (isAdmin && derived != null) {
      // Every branch the admin added comes with its key, locked with this password: opened here, never kept as sent.
      for (final b in branches) {
        if (b.wrappedKey == null) continue;
        try {
          keys[b.id] = await derived.unwrap(b.wrappedKey!);
        } on RowDecryptException {
          // altered on the way, or locked under an older password: that branch asks for its recovery code
        }
      }
    }
    ShopKey? key;
    final wrapped = json['wrappedKey'] as String?;
    if (derived != null && json['unlock'] == 'password' && wrapped != null) {
      try {
        key = await derived.unwrap(wrapped);
      } on RowDecryptException {
        key = null; // altered on the way: the app falls back to asking for the recovery code
      }
    }
    return SignedIn(
      unlocksWithPassword: json['unlock'] == 'password',
      key: key,
      token: json['token'] as String,
      displayName: json['displayName'] as String,
      clientName: json['clientName'] as String,
      siteName: json['siteName'] as String?,
      permissions: (json['permissions'] as num?)?.toInt() ?? 63,
      role: (json['role'] as String?) ?? 'owner',
      isAdmin: isAdmin,
      branches: [for (final b in branches) Branch(id: b.id, name: b.name, number: b.number, code: b.code, lastSeen: b.lastSeen)],
      keys: keys,
      login: isAdmin ? derived : null,
    );
  }

  @override
  Future<void> signOut() async {
    await _send(() => _http.post(_uri('auth/logout'), headers: _headers));
  }

  @override
  Future<void> switchToPasswordUnlock(String password, LockedLogin locked) async {
    await _send(() => _http.post(_uri('auth/password-unlock'),
        headers: _headers,
        body: jsonEncode({
          'password': password,
          'salt': locked.salt,
          'iterations': locked.iterations,
          'proof': locked.proof,
          'wrappedKey': locked.wrappedKey,
        })));
  }

  @override
  Future<RowPage> rows(String table, {String? cursor, int limit = 500}) async {
    final query = {'table': table, 'limit': '$limit', 'cursor': ?cursor};
    final json = await _send(() => _http.get(_uri('rows').replace(queryParameters: query), headers: _headers))
        as Map<String, dynamic>;
    return RowPage.fromJson(json);
  }

  @override
  Future<List<int>> rowIds(String table) async {
    final json = await _send(() => _http.get(_uri('row-ids').replace(queryParameters: {'table': table}), headers: _headers))
        as Map<String, dynamic>;
    return [for (final id in json['ids'] as List) (id as num).toInt()];
  }

  @override
  Future<Change> submit(ChangeKind kind, Map<String, dynamic> body, String idempotencyKey) async {
    final json = await _send(() => _http.post(_uri(kind.route),
        headers: {..._headers, 'Idempotency-Key': idempotencyKey}, body: jsonEncode(body))) as Map<String, dynamic>;
    return Change.fromJson(json);
  }

  @override
  Future<List<Change>> changes() async {
    final json = await _send(() => _http.get(_uri('commands?limit=50'), headers: _headers)) as List<dynamic>;
    return [for (final c in json) Change.fromJson(c as Map<String, dynamic>)];
  }

  @override
  Future<Change> discard(String id) async =>
      Change.fromJson(await _send(() => _http.delete(_uri('commands/$id'), headers: _headers)) as Map<String, dynamic>);
}
