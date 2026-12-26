import 'dart:async';
import 'dart:convert';
import 'dart:typed_data';

import 'package:http/http.dart' as http;

import 'models.dart';

/// The cloud said no. [code] is stable (`unauthorized`, `months_required`, `wrong_passphrase`...); [message] is a sentence to show.
class ApiException implements Exception {
  ApiException(this.status, this.code, this.message);

  final int status;
  final String code;
  final String message;

  bool get isUnauthorized => status == 401;

  @override
  String toString() => message;
}

/// Could not reach the cloud at all (no signal, wrong address, timeout).
class OfflineException implements Exception {
  OfflineException([this.detail]);
  final String? detail;

  @override
  String toString() => 'Could not reach the cloud. Check the connection and try again.';
}

/// Every call of the admin API (`/api/admin/v1`, docs/online/admin-api.md). Stateless apart from the token; one instance per sign-in.
class AdminApi {
  AdminApi(this.baseUrl, {http.Client? client, this.token, this.onUnauthorized, this.onChanged}) : _http = client ?? http.Client();

  final String baseUrl;
  final http.Client _http;
  String? token;

  /// Called when the cloud no longer accepts the token (expired, or signed out from another device).
  void Function()? onUnauthorized;

  /// Called after every change the cloud accepted (anything but a read or a sign-in), so every screen can show it.
  void Function()? onChanged;

  static const _timeout = Duration(seconds: 25);

  /// A file goes up or comes down: a phone's connection may need longer.
  static const _fileTimeout = Duration(seconds: 90);

  Uri _uri(String path, [Map<String, String?>? query]) {
    final q = {for (final e in (query ?? const {}).entries) if (e.value != null && e.value!.isNotEmpty) e.key: e.value!};
    return Uri.parse('$baseUrl/api/admin/v1$path').replace(queryParameters: q.isEmpty ? null : q);
  }

  /// Sends a request and gives back an accepted answer; a refusal is thrown as [ApiException]. The body is JSON, or [file] as it is.
  /// [quiet] is for a change no other screen shows (a request marked as seen): nothing loads again after it.
  Future<http.Response> _exchange(String method, String path,
      {Object? body, Uint8List? file, String? fileType, Map<String, String?>? query, bool quiet = false, String accept = 'application/json'}) async {
    final request = http.Request(method, _uri(path, query));
    request.headers['Accept'] = accept;
    if (token != null) request.headers['Authorization'] = 'Bearer $token';
    if (file != null) {
      request.headers['Content-Type'] = fileType!;
      request.bodyBytes = file;
    } else if (body != null) {
      request.headers['Content-Type'] = 'application/json';
      request.body = jsonEncode(body);
    }
    http.Response response;
    try {
      final timeout = file != null || accept != 'application/json' ? _fileTimeout : _timeout;
      response = await http.Response.fromStream(await _http.send(request).timeout(timeout)).timeout(timeout);
    } on TimeoutException {
      throw OfflineException('timeout');
    } on http.ClientException catch (e) {
      throw OfflineException(e.message);
    }
    if (response.statusCode >= 200 && response.statusCode < 300) {
      if (method != 'GET' && !quiet && !path.startsWith('/auth/')) onChanged?.call();
      return response;
    }

    var code = 'error';
    var message = 'The cloud answered ${response.statusCode}.';
    try {
      final error = jsonDecode(utf8.decode(response.bodyBytes));
      if (error is Map) {
        code = error['code'] as String? ?? code;
        message = error['message'] as String? ?? message;
      }
    } catch (_) {/* not JSON: keep the generic message */}
    if (response.statusCode == 401 && path != '/auth/login') onUnauthorized?.call();
    throw ApiException(response.statusCode, code, message);
  }

  Future<dynamic> _send(String method, String path,
      {Object? body, Uint8List? file, String? fileType, Map<String, String?>? query, bool quiet = false}) async {
    final response = await _exchange(method, path, body: body, file: file, fileType: fileType, query: query, quiet: quiet);
    final text = utf8.decode(response.bodyBytes);
    return text.isEmpty ? null : jsonDecode(text);
  }

  /// A file from the cloud, with the name it gives it.
  Future<CloudFile> _file(String path, {Map<String, String?>? query, required String name}) async {
    final response = await _exchange('GET', path, query: query, accept: '*/*');
    return CloudFile(fileNameOf(response.headers['content-disposition']) ?? name, response.bodyBytes);
  }

  Future<Json> _object(String method, String path, {Object? body, Map<String, String?>? query}) async =>
      ((await _send(method, path, body: body, query: query)) as Map).cast<String, dynamic>();

  Future<List<Json>> _list(String path, {Map<String, String?>? query}) async => jsonList(await _send('GET', path, query: query));

  // ---- sign-in ----

  /// Signs in; the token is kept on this object and returned for safe keeping.
  Future<String> login(String username, String password, {String? deviceName}) async {
    final j = await _object('POST', '/auth/login', body: {'username': username, 'password': password, 'deviceName': deviceName});
    return token = j['token'] as String;
  }

  Future<void> logout() => _send('POST', '/auth/logout');
  Future<Me> me() async => Me.fromJson(await _object('GET', '/me'));
  Future<List<SessionInfo>> sessions() async => (await _list('/sessions')).map(SessionInfo.fromJson).toList();
  Future<void> revokeSession(int id) => _send('DELETE', '/sessions/$id');

  // ---- overview and clients ----

  Future<Overview> overview() async => Overview.fromJson(await _object('GET', '/overview'));

  /// [filter] is `connected`, `waiting`, `attention`, `offline` (POS only) or `menu` (online menu only).
  Future<List<ClientRow>> clients({String? search, String? filter}) async =>
      (await _list('/clients', query: {'search': search, 'filter': filter})).map(ClientRow.fromJson).toList();

  Future<NewClientResult> createClient({
    required String name,
    String? phone,
    String? email,
    String? notes,
    required ClientType type,
    DateTime? until,
  }) async =>
      NewClientResult.fromJson(await _object('POST', '/clients', body: {
        'name': name, 'phone': phone, 'email': email, 'notes': notes, 'type': type.code,
        // The last day of Online they paid for; null is none yet.
        'until': until == null ? null : isoDay(until),
      }));

  Future<ClientDetail> client(int id) async => ClientDetail.fromJson(await _object('GET', '/clients/$id'));

  Future<ClientDetail> updateClient(int id, {required String name, String? phone, String? email, String? notes}) async =>
      ClientDetail.fromJson(await _object('PUT', '/clients/$id', body: {'name': name, 'phone': phone, 'email': email, 'notes': notes}));

  Future<void> setClientActive(int id, bool active) => _send('POST', '/clients/$id/${active ? 'activate' : 'deactivate'}');
  Future<void> removeClient(int id) => _send('DELETE', '/clients/$id');

  /// Online on gives a client with no branch its first one, and that branch's link (shown once).
  Future<LinkResult?> setOnline(int id, bool online) async {
    final j = await _object('POST', '/clients/$id/online/${online ? 'enable' : 'disable'}');
    return j['link'] is Map ? LinkResult.fromJson((j['link'] as Map).cast<String, dynamic>()) : null;
  }

  /// An online-menu-only client bought the POS: POS + Online, with a branch and its link (shown once).
  Future<LinkResult?> addPos(int id) async {
    final j = await _object('POST', '/clients/$id/pos/enable');
    return j['link'] is Map ? LinkResult.fromJson((j['link'] as Map).cast<String, dynamic>()) : null;
  }

  /// They bought only the online menu: the POS, and branches that never connected, go. Refused once a branch has connected or a
  /// licence key is on record.
  Future<void> makeMenuOnly(int id) => _send('POST', '/clients/$id/pos/disable');

  Future<List<ClientEvent>> events(int id, {int take = 50}) async =>
      (await _list('/clients/$id/events', query: {'take': '$take'})).map(ClientEvent.fromJson).toList();

  // ---- the Online subscription ----

  /// Sets the last day of Online exactly: later to renew, earlier to correct a mistake.
  Future<Subscription> setEndDate(int id, DateTime until) async =>
      Subscription.fromJson(await _object('PUT', '/clients/$id/subscription', body: {'until': isoDay(until)}));

  Future<Subscription> setSuspended(int id, bool suspended) async =>
      Subscription.fromJson(await _object('POST', '/clients/$id/subscription/${suspended ? 'suspend' : 'resume'}'));

  // ---- branches ----

  /// Adds a branch; its connection link comes with it (shown once).
  Future<NewSite> addSite(int clientId, String name, {String? machineId}) async =>
      NewSite.fromJson(await _object('POST', '/clients/$clientId/sites', body: {'name': name, 'machineId': machineId}));

  Future<SiteDetail> site(String id) async => SiteDetail.fromJson(await _object('GET', '/sites/$id'));

  Future<SiteDetail> updateSite(String id, String name, {String? machineId}) async =>
      SiteDetail.fromJson(await _object('PUT', '/sites/$id', body: {'name': name, 'machineId': machineId}));

  Future<void> removeSite(String id) => _send('DELETE', '/sites/$id');
  Future<LinkResult> newLink(String id) async => LinkResult.fromJson(await _object('POST', '/sites/$id/link'));
  Future<SiteDetail> disconnect(String id) async => SiteDetail.fromJson(await _object('POST', '/sites/$id/disconnect'));
  Future<SiteDetail> resync(String id) async => SiteDetail.fromJson(await _object('POST', '/sites/$id/resync'));

  Future<SiteDetail> setSiteDisabled(String id, bool disabled) async =>
      SiteDetail.fromJson(await _object('POST', '/sites/$id/${disabled ? 'disable' : 'enable'}'));

  // ---- phone logins ----

  Future<List<OwnerLogin>> logins(int clientId) async => (await _list('/clients/$clientId/logins')).map(OwnerLogin.fromJson).toList();

  /// A login sees one branch ([siteId]) or, as an [admin], every branch and the total. A client with several branches needs one of the
  /// two; an online-menu-only client neither.
  Future<LoginHandOver> addLogin(int clientId,
          {required String signIn, String? displayName, String? password, String role = 'owner', String? siteId, bool admin = false}) async =>
      LoginHandOver.fromJson(await _object('POST', '/clients/$clientId/logins', body: {
        'signIn': signIn, 'displayName': displayName, 'password': password, 'role': role,
        if (admin) 'isAdmin': true else 'siteId': ?siteId,
      }));

  Future<OwnerLogin> updateLogin(int clientId, int loginId, {String? role, bool? isActive, bool? isAdmin, String? siteId}) async =>
      OwnerLogin.fromJson(await _object('PUT', '/clients/$clientId/logins/$loginId',
          body: {'role': ?role, 'isActive': ?isActive, 'isAdmin': ?isAdmin, 'siteId': ?siteId}));

  Future<LoginHandOver> resetPassword(int clientId, int loginId) async =>
      LoginHandOver.fromJson(await _object('POST', '/clients/$clientId/logins/$loginId/reset-password'));

  Future<void> removeLogin(int clientId, int loginId) => _send('DELETE', '/clients/$clientId/logins/$loginId');

  // ---- finance ----

  Future<FinanceOptions> financeOptions() async => FinanceOptions.fromJson(await _object('GET', '/finance/options'));

  /// [period] is `m=2026-11` or `y=2026`; null for this month.
  Future<FinanceSummary> financeSummary([String? period]) async {
    final parts = (period ?? '').split('=');
    return FinanceSummary.fromJson(await _object('GET', '/finance/summary', query: parts.length == 2 ? {parts[0]: parts[1]} : null));
  }

  Future<List<Payment>> clientPayments(int clientId) async => (await _list('/clients/$clientId/payments')).map(Payment.fromJson).toList();
  Future<Payment> payment(int id) async => Payment.fromJson(await _object('GET', '/finance/payments/$id'));

  Map<String, Object?> _paymentBody(int? clientId, String? payer, double amount, DateTime date, String method, List<String> purposes,
          String? reference, String? note) =>
      {
        'clientId': clientId,
        'payer': payer,
        'amount': amount,
        'date': isoDay(date),
        'method': method,
        'purposes': purposes,
        'reference': reference,
        'note': note,
      };

  Future<Payment> savePayment({
    int? id,
    int? clientId,
    String? payer,
    required double amount,
    required DateTime date,
    required String method,
    required List<String> purposes,
    String? reference,
    String? note,
  }) async {
    final body = _paymentBody(clientId, payer, amount, date, method, purposes, reference, note);
    return Payment.fromJson(id == null
        ? await _object('POST', '/finance/payments', body: body)
        : await _object('PUT', '/finance/payments/$id', body: body));
  }

  Future<void> deletePayment(int id) => _send('DELETE', '/finance/payments/$id');

  Future<Expense> expense(int id) async => Expense.fromJson(await _object('GET', '/finance/expenses/$id'));

  Future<Expense> saveExpense({int? id, required double amount, required DateTime date, required String category, String? payee, String? note}) async {
    final body = {'amount': amount, 'date': isoDay(date), 'category': category, 'payee': payee, 'note': note};
    return Expense.fromJson(id == null
        ? await _object('POST', '/finance/expenses', body: body)
        : await _object('PUT', '/finance/expenses/$id', body: body));
  }

  Future<void> deleteExpense(int id) => _send('DELETE', '/finance/expenses/$id');

  Future<List<Budget>> budgets() async => (await _list('/finance/budgets')).map(Budget.fromJson).toList();

  /// From [month] (yyyy-MM) on; a null amount means none from that month.
  Future<void> setBudget(String month, {double? incomeTarget, double? spendingLimit}) =>
      _send('PUT', '/finance/budgets/$month', body: {'incomeTarget': incomeTarget, 'spendingLimit': spendingLimit});

  Future<void> deleteBudget(String month) => _send('DELETE', '/finance/budgets/$month');

  /// Every payment and expense of a period as a CSV file.
  Future<CloudFile> exportFinance([String? period]) {
    final parts = (period ?? '').split('=');
    return _file('/finance/export', query: parts.length == 2 ? {parts[0]: parts[1]} : null, name: 'finance.csv');
  }

  // ---- demo requests ----

  /// [show] is `open` (to call back, the default), `done` or `all`.
  Future<DemoList> demoRequests({String show = 'open'}) async => DemoList.fromJson(await _object('GET', '/demo-requests', query: {'show': show}));

  /// Every request counts as seen: the badge clears.
  Future<void> seeDemoRequests() => _send('POST', '/demo-requests/seen', quiet: true);
  Future<void> setDemoDone(int id, bool done) => _send('PUT', '/demo-requests/$id', body: {'done': done});
  Future<void> deleteDemoRequest(int id) => _send('DELETE', '/demo-requests/$id');

  /// Tries the server's email settings; answers with who it was sent to.
  Future<List<String>> sendDemoTestEmail() async => stringList(((await _send('POST', '/demo-requests/test-email', quiet: true)) as Map)['sentTo']);

  // ---- online menus ----

  /// Every client with Online or a menu, the last changed first.
  Future<List<MenuRow>> menus() async => (await _list('/menus')).map(MenuRow.fromJson).toList();

  /// The items spreadsheet made for this menu: its sections in a dropdown and a price column per order type.
  Future<CloudFile> menuTemplate(int clientId) => _file('/clients/$clientId/menu/template', name: 'menu-items.xlsx');

  static const _xlsx = 'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet';

  /// Reads and checks a filled spreadsheet. Nothing is saved.
  Future<MenuImportResult> checkMenuFile(int clientId, Uint8List file) async =>
      MenuImportResult.fromJson(((await _send('POST', '/clients/$clientId/menu/import', file: file, fileType: _xlsx, quiet: true)) as Map).cast<String, dynamic>());

  /// Checks the lines again after a correction, or with [apply] puts them on the menu.
  Future<MenuImportResult> importMenuRows(int clientId, List<MenuImportRow> rows, {required bool apply}) async =>
      MenuImportResult.fromJson(((await _send('POST', '/clients/$clientId/menu/import/rows',
              query: {if (apply) 'apply': 'true'}, body: {'rows': [for (final r in rows) r.toJson()]}, quiet: !apply)) as Map)
          .cast<String, dynamic>());

  // ---- licences ----

  Future<Prices> prices() async => Prices.fromJson(await _object('GET', '/licenses/prices'));

  /// The issued.csv next to the private key on the provider's PC: every key issued there, without the key text.
  Future<LicenceImport> importLicences(Uint8List csv) async =>
      LicenceImport.fromJson(((await _send('POST', '/licenses/import', file: csv, fileType: 'text/csv')) as Map).cast<String, dynamic>());

  /// [show] is `current` (default), `attention`, `unassigned` or `all`.
  Future<List<Licence>> licences({String show = 'current', String? search, int? clientId}) async =>
      (await _list('/licenses', query: {'show': show, 'search': search, 'clientId': clientId?.toString()})).map(Licence.fromJson).toList();

  Future<List<Licence>> clientLicences(int clientId) async => (await _list('/clients/$clientId/licenses')).map(Licence.fromJson).toList();
  Future<Licence> licence(int id) async => Licence.fromJson(await _object('GET', '/licenses/$id'));
  Future<Signer> signer() async => Signer.fromJson(await _object('GET', '/licenses/signer'));

  /// Signs a key on the server. The passphrase unlocks the signing key for this one call and is never stored.
  Future<IssuedLicence> issueLicence({
    int? clientId,
    required String machineId,
    String? customer,
    required String kind,
    required String plan,
    int seats = 1,
    int? days,
    DateTime? until,
    String? note,
    double? paymentAmount,
    String? paymentMethod,
    required String passphrase,
  }) async =>
      IssuedLicence.fromJson(await _object('POST', '/licenses/issue', body: {
        'clientId': clientId,
        'machineId': machineId,
        'customer': customer,
        'kind': kind,
        'plan': plan,
        'seats': seats,
        'days': days,
        'until': until == null ? null : isoDay(until),
        'note': note,
        'paymentAmount': paymentAmount,
        'paymentMethod': paymentMethod,
        'passphrase': passphrase,
      }));

  /// Records a key issued elsewhere (the signature is checked).
  Future<Licence> recordLicence(String key, {int? clientId, String? note}) async =>
      Licence.fromJson(await _object('POST', '/licenses/record', body: {'key': key, 'clientId': clientId, 'note': note}));

  /// Links the licence to [clientId] (null unlinks) and sets its note. Missing fields are kept by the cloud, so both are always sent.
  Future<Licence> updateLicence(int id, {int? clientId, String? note}) async =>
      Licence.fromJson(await _object('PUT', '/licenses/$id', body: {'clientId': clientId, 'note': note}));

  Future<void> deleteLicence(int id) => _send('DELETE', '/licenses/$id');
}

/// A file the cloud made.
class CloudFile {
  CloudFile(this.name, this.bytes);
  final String name;
  final Uint8List bytes;
}

/// The file name in a Content-Disposition header, the UTF-8 one (filename*) when there is one: menus have Arabic names.
String? fileNameOf(String? header) {
  if (header == null) return null;
  final wide = RegExp(r"filename\*=UTF-8''([^;]+)", caseSensitive: false).firstMatch(header)?.group(1);
  if (wide != null) {
    try {
      return Uri.decodeComponent(wide.trim());
    } catch (_) {/* badly encoded: use the plain one */}
  }
  final plain = RegExp(r'filename="?([^";]+)"?', caseSensitive: false).firstMatch(header)?.group(1)?.trim();
  return plain == null || plain.isEmpty ? null : plain;
}

String isoDay(DateTime d) =>
    '${d.year.toString().padLeft(4, '0')}-${d.month.toString().padLeft(2, '0')}-${d.day.toString().padLeft(2, '0')}';
