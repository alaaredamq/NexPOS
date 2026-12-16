import 'dart:async';

import 'package:flutter/foundation.dart';
import 'package:flutter_secure_storage/flutter_secure_storage.dart';

import '../api/owner_api.dart';
import '../crypto/shop_key.dart';
import '../state/permissions.dart';
import '../state/session.dart';

/// A shop row as the phone keeps it: column name -> value, only the columns the screens use.
typedef ShopRow = Map<String, dynamic>;

/// Where the shop's keys live, one per branch. The real one is the phone's secure storage (Keychain / Keystore); tests use memory.
/// [branch] is the branch id for an admin; '' for a login with one shop (the key every phone kept before branches).
abstract class KeyStore {
  Future<ShopKey?> read([String branch = '']);
  Future<void> write(ShopKey? key, [String branch = '']);

  /// Forgets every branch's key (signing out, or locking the data).
  Future<void> clearAll();
}

class SecureKeyStore implements KeyStore {
  const SecureKeyStore();
  static const _name = 'shop_key';
  static const _storage = FlutterSecureStorage();

  static String _slot(String branch) => branch.isEmpty ? _name : '$_name:$branch';

  @override
  Future<void> clearAll() async {
    final all = await _storage.readAll();
    for (final name in all.keys.where((k) => k == _name || k.startsWith('$_name:'))) {
      await _storage.delete(key: name);
    }
  }

  @override
  Future<ShopKey?> read([String branch = '']) async {
    final text = await _storage.read(key: _slot(branch));
    if (text == null) return null;
    try {
      return ShopKey.fromBase64(text);
    } catch (_) {
      return null; // damaged: ask for the code again rather than fail
    }
  }

  @override
  Future<void> write(ShopKey? key, [String branch = '']) =>
      key == null ? _storage.delete(key: _slot(branch)) : _storage.write(key: _slot(branch), value: key.toBase64());
}

class MemoryKeyStore implements KeyStore {
  final Map<String, ShopKey> slots = {};

  /// The key of a login with one shop.
  ShopKey? get value => slots[''];
  set value(ShopKey? key) => key == null ? slots.remove('') : slots[''] = key;

  @override
  Future<ShopKey?> read([String branch = '']) async => slots[branch];
  @override
  Future<void> write(ShopKey? key, [String branch = '']) async => key == null ? slots.remove(branch) : slots[branch] = key;
  @override
  Future<void> clearAll() async => slots.clear();
}

/// How typing the recovery code ended.
enum Unlock {
  /// The key opens this shop's data.
  ok,

  /// Not a recovery code: a typo or the wrong length. Nothing was tried against the data.
  invalid,

  /// A well-formed code, but it does not open this shop's data (the code of another shop, or an old one).
  wrongKey,

  /// A good code, but the shop has not sent anything yet, so there is nothing to check it against. It is kept.
  unverified,
}

/// The shop's copy on this phone. The cloud only ever hands over ciphertext; this class holds the key, decrypts, and keeps the
/// rows in memory for the screens. Nothing readable is written to disk.
///
/// Only the columns the screens use are kept, so a shop with tens of thousands of receipts stays small in memory.
class ShopData extends ChangeNotifier {
  ShopData(this._session, this._keys) {
    _wasSignedIn = _session.signedIn;
    _slot = _session.branchId ?? '';
    _session.addListener(_onSession);
  }

  /// Which key this copy is opened with: the admin's chosen branch, or '' for a login with one shop.
  String _slot = '';

  /// Branches whose key this phone holds, for the picker ("needs its recovery code").
  final Set<String> _keyed = {};
  bool hasKeyFor(String branchId) => _keyed.contains(branchId);

  /// This phone holds the key of at least one branch: a branch it lacks most likely needs its recovery code, not the password.
  bool get hasAnyBranchKey => _keyed.isNotEmpty;

  /// A branch's key, for "All branches", which opens each branch with its own. Null when this phone does not hold it.
  Future<ShopKey?> keyFor(String branchId) => _keys.read(branchId);

  /// Table -> the columns worth keeping. Everything else in a row is dropped as soon as it is decrypted.
  static const Map<String, Set<String>> kept = {
    'Currencies': {'Name', 'Code', 'Notation', 'IsDefault', 'IsActive', 'IsDeleted'},
    'PaymentMethods': {'Name', 'IsDefault', 'IsDeleted'},
    'ProductCategories': {'Name', 'IsActive'},
    'Suppliers': {'Name', 'Phone', 'Balance', 'CurrencyId', 'IsActive', 'IsDeleted', 'OrderNumber'},
    'Customers': {'FirstName', 'LastName', 'PhoneNumber', 'Address', 'City', 'Balance', 'IsActive', 'IsDeleted'},
    'Products': {
      'Name', 'Barcode', 'StockQuantity', 'MinimumStock', 'SellingPrice', 'CostPrice', 'CurrencyId', 'CategoryId', 'SupplierId', 'Unit',
      'IsActive', 'IsDeleted',
    },
    // The ledger behind a customer's balance (sales on account, payments, corrections).
    'CustomerDebtTransactions': {'CustomerId', 'Amount', 'Type', 'Note', 'CreatedAt', 'IsDeleted'},
    // The cash drawer: who opened it, the money in and out, and what was counted at close.
    'Users': {'FirstName', 'LastName', 'Username', 'IsDeleted'},
    'CashDrawerSession': {
      'UserId', 'OpenedAt', 'ClosedAt', 'IsOpen', 'OpeningCash', 'ExpectedCash', 'ActualCash', 'OpeningNotes', 'ClosingNotes', 'IsDeleted',
    },
    'CashDrop': {'CashDrawerSessionId', 'Amount', 'DroppedAt', 'Reason', 'IsDeleted'},
    // Last and largest: the screens fill in table by table, small ones first.
    'Receipts': {
      'ReceiptNumber', 'ReceiptDate', 'TotalAmount', 'SubTotal', 'DiscountAmount', 'TaxAmount', 'AmountPaid', 'CurrencyId', 'CustomerId',
      'CustomerName', 'PaymentMethodId', 'OrderId', 'IsVoid', 'VoidReason', 'IsDeleted',
    },
    'ReceiptItems': {'ReceiptId', 'ProductId', 'ProductName', 'Quantity', 'Unit', 'UnitPrice', 'DiscountAmount', 'LineTotal', 'IsDeleted'},
    // Which drawer session each sale belongs to (only what the drawer needs).
    'Orders': {'CashDrawerSessionId', 'Status', 'TotalAmount', 'CurrencyId', 'IsDeleted'},
  };

  final Session _session;
  final KeyStore _keys;

  ShopKey? _key;
  final Map<String, Map<int, ShopRow>> _rows = {for (final t in kept.keys) t: {}};
  final Map<String, String?> _cursors = {};

  bool _wasSignedIn = false;
  bool _loading = false;
  Object? _error;
  DateTime? _asOf;
  DateTime? _loadedAt;
  String? _shopPlan;

  bool get hasKey => _key != null;

  /// The shop key, for sealing what the phone sends and opening what comes back. Null while locked.
  ShopKey? get key => _key;
  bool get loading => _loading;

  /// Why the last refresh failed, or null.
  Object? get error => _error;

  /// When the shop PC last sent anything to the cloud (not when this phone last asked).
  DateTime? get asOf => _asOf;

  /// Set once a refresh has fully completed on this phone.
  bool get hasData => _loadedAt != null;

  /// The shop runs the Basic licence plan: no suppliers, so the app hides them (stock counts are in every plan). Unknown (an older shop PC or
  /// cloud) counts as Pro, which is what every shop was before plans. The shop PC refuses a Pro change itself either way.
  bool get isBasic => _shopPlan == 'Basic';

  Future<void> restore() async {
    if (_session.signedIn) {
      _slot = _session.branchId ?? '';
      _key = await _keys.read(_slot);
      await _loadKeyed();
    } else {
      await _keys.clearAll(); // keys left behind by a sign-in that is gone belong to nobody
    }
    notifyListeners();
  }

  Future<void> _loadKeyed() async {
    _keyed.clear();
    for (final b in _session.branches) {
      if (await _keys.read(b.id) != null) _keyed.add(b.id);
    }
  }

  /// Signing out (or an expired sign-in) takes the key and the shop's rows with it, so the next person on this phone starts clean.
  void _onSession() {
    final signedIn = _session.signedIn;
    if (_wasSignedIn && !signedIn) clear();
    _wasSignedIn = signedIn;

    // A login made on the shop PC opened the key with its password at sign-in: keep it, as if the recovery code had been typed.
    // Taken here, in the same notification, so the home screen never shows "locked" in between.
    final fresh = signedIn ? _session.takeFreshKeys() : const <String, ShopKey>{};
    final slot = signedIn ? (_session.branchId ?? '') : '';
    final moved = slot != _slot;
    _slot = slot;
    if (fresh.isNotEmpty) {
      for (final e in fresh.entries) {
        unawaited(_keys.write(e.value, e.key));
        if (e.key.isNotEmpty) _keyed.add(e.key);
      }
      if (fresh[slot] != null || moved) {
        _key = fresh[slot];
        _resetRows();
        _error = null;
        notifyListeners();
      }
      if (_key == null) unawaited(_openSlot(slot)); // this branch's key, kept on the phone from its recovery code
    } else if (moved) {
      // An admin chose another branch: that branch's own copy, opened with its own key (or its recovery code, once).
      _key = null;
      _resetRows();
      _error = null;
      notifyListeners();
      unawaited(_openSlot(slot));
    }
  }

  Future<void> _openSlot(String slot) async {
    final key = await _keys.read(slot);
    if (slot != _slot || key == null) return; // moved on meanwhile
    _key = key;
    notifyListeners();
    unawaited(refresh());
  }

  @override
  void dispose() {
    _session.removeListener(_onSession);
    super.dispose();
  }

  /// Checks [code] against the shop's own data, then keeps the key. A code that does not open the data is not kept.
  Future<Unlock> unlock(String code) async {
    final key = ShopKey.parseRecoveryCode(code);
    if (key == null) return Unlock.invalid;

    var checked = false;
    for (final table in ['Currencies', 'Products', 'Customers', 'Receipts'].where(_mayRead)) {
      final RowPage page;
      try {
        page = await _guarded(() => _session.api.rows(table, limit: 1));
      } on ApiException catch (e) {
        if (e.status == 403 && e.code == 'forbidden') continue; // this login may not read that table: check the key against another
        rethrow;
      }
      if (page.rows.isEmpty) continue;
      try {
        await key.decryptRow(table, page.rows.first.id, page.rows.first.payload);
        checked = true;
        break;
      } on RowDecryptException {
        return Unlock.wrongKey;
      }
    }

    await _keys.write(key, _slot);
    if (_slot.isNotEmpty) _keyed.add(_slot);
    _key = key;
    _resetRows();
    notifyListeners();
    // A console-made login: lock this key, proven against the shop's real rows, with the login's password, so next time the
    // password alone opens the data. An admin whose password already does that leaves this branch's key the same way.
    // Only a checked key: an unverified one could lock the wrong key in for good.
    if (checked) {
      if (_session.isAdmin && _session.unlocksWithPassword) {
        unawaited(_session.addBranchKey(key));
      } else {
        unawaited(_session.switchToPasswordUnlock(key));
      }
    }
    return checked ? Unlock.ok : Unlock.unverified;
  }

  /// Forget the keys (every branch's) and everything read with them (sign-out, or the owner chose to lock).
  Future<void> clear() async {
    await _keys.clearAll();
    _keyed.clear();
    _key = null;
    _resetRows();
    _error = null;
    notifyListeners();
  }

  void _resetRows() {
    for (final t in _rows.values) {
      t.clear();
    }
    _cursors.clear();
    _asOf = null;
    _loadedAt = null;
    _shopPlan = null; // each branch has its own plan
  }

  /// Brings the phone up to date with the cloud. With [prune], rows the shop has deleted are dropped too (a few cheap requests; the
  /// shop mostly marks things deleted, which arrives as an ordinary change).
  Future<void> refresh({bool prune = false}) async {
    final key = _key;
    final slot = _slot;
    if (key == null || _loading || !_session.signedIn) return;
    final api = _session.api; // fixed to this branch for the whole refresh, like the key
    _loading = true;
    _error = null;
    notifyListeners();
    try {
      for (final table in kept.keys.where(_mayRead)) {
        if (slot != _slot) return; // the admin moved to another branch: these rows are not wanted any more
        await _pullTable(api, key, table, slot);
        if (slot != _slot) return;
        notifyListeners(); // small tables first, so the screens fill in as the big ones arrive
      }
      if (prune) {
        for (final table in kept.keys.where(_mayRead)) {
          if (slot != _slot) return;
          try {
            final alive = (await _guarded(() => api.rowIds(table))).toSet();
            _rows[table]!.removeWhere((id, _) => !alive.contains(id));
          } on ApiException catch (e) {
            if (e.status != 403) rethrow;
          }
        }
      }
      _loadedAt = DateTime.now();
    } on RowDecryptException {
      // The shop changed its key (or reset): what we hold is no longer readable. Ask for the new code (this branch's only).
      await _keys.write(null, slot);
      _keyed.remove(slot);
      if (slot == _slot) {
        _key = null;
        _resetRows();
      }
    } catch (e) {
      if (slot == _slot) _error = e;
    } finally {
      _loading = false;
      notifyListeners();
      if (slot != _slot && _key != null) unawaited(refresh()); // the branch moved while loading: load the one now chosen
    }
  }

  /// Whether this login may read [table]. The cloud enforces the same rule; asking only for what is allowed saves refused requests.
  bool _mayRead(String table) => Perm.mayRead(_session.permissions, table);

  Future<void> _pullTable(OwnerApi api, ShopKey key, String table, String slot) async {
    final keep = kept[table]!;
    while (true) {
      if (slot != _slot) return;
      final RowPage page;
      try {
        page = await _guarded(() => api.rows(table, cursor: _cursors[table]));
      } on ApiException catch (e) {
        if (e.status == 403 && e.code == 'forbidden') return; // this login lost access to the table (its role changed): skip it
        rethrow;
      }
      final opened = <int, ShopRow>{};
      for (final row in page.rows) {
        final plain = await key.decryptRow(table, row.id, row.payload);
        opened[row.id] = {for (final c in keep) c: plain[c]};
      }
      if (slot != _slot) return; // another branch's rows by now: dropped, never mixed in
      _rows[table]!.addAll(opened);
      _cursors[table] = page.nextCursor;
      if (page.asOf != null) _asOf = page.asOf;
      if (page.shopPlan != null) _shopPlan = page.shopPlan;
      if (!page.hasMore) return;
    }
  }

  /// Runs a cloud call; an expired sign-in sends the owner back to the sign-in screen.
  Future<T> _guarded<T>(Future<T> Function() call) async {
    try {
      return await call();
    } on ApiException catch (e) {
      if (e.isUnauthorized) await _session.handleUnauthorized();
      rethrow;
    }
  }

  /// Puts a row in directly, as if it had arrived decrypted. For tests of what the screens compute.
  @visibleForTesting
  void seed(String table, int id, ShopRow row) {
    _rows[table]![id] = row;
    _loadedAt ??= DateTime.now();
  }

  /// Sets the plan as if the cloud had reported it. For tests of what the screens show on Basic.
  @visibleForTesting
  void seedPlan(String plan) => _shopPlan = plan;

  // ---- reading ----

  /// Rows of [table] the shop has not deleted, by id.
  Iterable<MapEntry<int, ShopRow>> live(String table) =>
      _rows[table]!.entries.where((e) => !flag(e.value['IsDeleted']));

  ShopRow? row(String table, int? id) => id == null ? null : _rows[table]![id];

  /// The choices the add-forms offer, from the shop's own categories, suppliers and currencies.
  Lookups get lookups {
    final suppliers = live('Suppliers').where((e) => flag(e.value['IsActive'])).toList()
      ..sort((a, b) {
        final byOrder = (a.value['OrderNumber'] == null ? 1 : 0).compareTo(b.value['OrderNumber'] == null ? 1 : 0);
        if (byOrder != 0) return byOrder;
        final order = toNum(a.value['OrderNumber']).compareTo(toNum(b.value['OrderNumber']));
        return order != 0 ? order : text(a.value['Name']).compareTo(text(b.value['Name']));
      });
    final categories = _rows['ProductCategories']!.entries.where((e) => flag(e.value['IsActive'])).toList()
      ..sort((a, b) => text(a.value['Name']).compareTo(text(b.value['Name'])));
    final currencies = live('Currencies').where((e) => flag(e.value['IsActive'])).toList()
      ..sort((a, b) {
        final byDefault = (flag(b.value['IsDefault']) ? 1 : 0).compareTo(flag(a.value['IsDefault']) ? 1 : 0);
        return byDefault != 0 ? byDefault : text(a.value['Name']).compareTo(text(b.value['Name']));
      });
    return Lookups(
      categories: [for (final c in categories) Option(c.key, text(c.value['Name']))],
      suppliers: [for (final s in suppliers) Option(s.key, text(s.value['Name']))],
      currencies: [
        for (final c in currencies)
          CurrencyOption(c.key, text(c.value['Code']), text(c.value['Notation']), flag(c.value['IsDefault'])),
      ],
      asOf: _asOf,
    );
  }
}

// ---- reading what the till stores ----
// SQLite hands back numbers as numbers or as text, booleans as 0/1, dates as text. Be forgiving, never throw on a odd value.

double toNum(Object? v) => v is num ? v.toDouble() : (double.tryParse('${v ?? ''}') ?? 0);

bool flag(Object? v) => v == true || v == 1 || v == '1' || (v is String && v.toLowerCase() == 'true');

String text(Object? v) => v == null ? '' : '$v';

/// A date the till stored in UTC ("2026-11-07 17:23:57.1234567"), as a UTC DateTime. Null when it cannot be read.
DateTime? utcDate(Object? v) {
  if (v == null) return null;
  var s = '$v'.trim().replaceFirst(' ', 'T');
  if (s.isEmpty) return null;
  final hasZone = s.endsWith('Z') || RegExp(r'[+-]\d\d:?\d\d$').hasMatch(s.length > 10 ? s.substring(10) : '');
  // Dart reads up to microseconds; the till writes ticks (7 digits).
  s = s.replaceFirstMapped(RegExp(r'(\.\d{6})\d+'), (m) => m[1]!);
  return DateTime.tryParse(hasZone ? s : '${s}Z');
}
