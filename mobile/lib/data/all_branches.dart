import 'dart:async';

import 'package:flutter/foundation.dart';

import '../api/owner_api.dart';
import '../crypto/shop_key.dart';
import '../state/session.dart';
import 'shop_data.dart';

/// Every branch side by side, for an admin. The cloud cannot add up what it cannot read, so this reads each branch's own copy with
/// that branch's own key and adds them up here on the phone, as the owner website's "All branches" page does. A branch whose key this
/// phone does not hold, or that could not be read, is named next to the totals, never left out quietly. Products are matched across
/// branches on the barcode only, never by name.
class AllBranches extends ChangeNotifier {
  AllBranches(this._session, this._shop, {DateTime Function()? clock}) : _clock = clock ?? DateTime.now;

  final Session _session;
  final ShopData _shop;
  final DateTime Function() _clock;

  /// Only the columns the sums use.
  static const kept = <String, Set<String>>{
    'Currencies': {'Code', 'Notation', 'IsDefault', 'RateToUSD', 'IsDeleted'},
    'Products': {'Name', 'Barcode', 'StockQuantity', 'MinimumStock', 'SellingPrice', 'CurrencyId', 'Unit', 'IsActive', 'IsDeleted'},
    'Customers': {'Balance', 'IsDeleted'},
    'ProductBatches': {'ProductId', 'ExpiryDate', 'Quantity', 'IsDeleted'},
    'Expenses': {'ExpenseDate', 'Amount', 'CurrencyId', 'Status', 'IsDeleted'},
    'Receipts': {'ReceiptDate', 'TotalAmount', 'CurrencyId', 'IsVoid', 'IsDeleted'},
    'ReceiptItems': {'ReceiptId', 'ProductId', 'ProductName', 'ProductBarcode', 'Quantity', 'Unit', 'LineTotal', 'IsDeleted'},
  };

  /// Read whole. Receipts and their lines are read newest first, only back to the start of the period.
  static const whole = ['Currencies', 'Products', 'Customers', 'ProductBatches', 'Expenses'];

  /// How far below the period's first receipt to keep reading lines: lines of one sale can land a little out of order.
  static const _slack = 3;

  Period period = Period.today;
  DateTime? pickedFrom;
  DateTime? pickedTo;
  List<BranchFigures> branches = const [];
  int _gen = 0;
  DateTime _from = DateTime(2000);
  DateTime _end = DateTime(2000);

  /// The first day counted and the day after the last, local time.
  DateTime get from => _from;
  DateTime get end => _end;

  bool get loading => branches.any((b) => b.state == BranchState.loading);
  List<BranchFigures> get ready => [for (final b in branches) if (b.state == BranchState.ok) b];

  void setPeriod(Period p, {DateTime? from, DateTime? to}) {
    period = p;
    if (p == Period.picked) {
      pickedFrom = from;
      pickedTo = to;
    }
    unawaited(load());
  }

  ({DateTime from, DateTime end}) _range() {
    final now = _clock();
    final today = DateTime(now.year, now.month, now.day);
    var from = today, to = today;
    switch (period) {
      case Period.today:
        break;
      case Period.yesterday:
        from = to = today.subtract(const Duration(days: 1));
      case Period.week:
        from = today.subtract(const Duration(days: 6));
      case Period.month:
        from = DateTime(today.year, today.month, 1);
      case Period.picked:
        if (pickedFrom != null && pickedTo != null) {
          from = DateTime(pickedFrom!.year, pickedFrom!.month, pickedFrom!.day);
          to = DateTime(pickedTo!.year, pickedTo!.month, pickedTo!.day);
        }
    }
    return (from: from, end: DateTime(to.year, to.month, to.day + 1));
  }

  /// Reads every branch again for the chosen period. A newer call wins: an older one's answers are dropped.
  Future<void> load() async {
    if (!_session.signedIn) return;
    final gen = ++_gen;
    final range = _range();
    _from = range.from;
    _end = range.end;
    branches = [for (final b in _session.branches) BranchFigures(b)];
    notifyListeners();

    // When each branch last reached the cloud is not secret, so even a branch this phone cannot open shows it.
    try {
      final fresh = {for (final b in await _session.api.branches()) b.id: b.lastSeen};
      if (gen != _gen) return;
      for (final b in branches) {
        b.lastSeen = fresh[b.branch.id] ?? b.branch.lastSeen;
      }
    } catch (_) {
      // the list from sign-in will do
    }
    await Future.wait([for (final b in branches) _loadBranch(b, gen)]);
  }

  Future<void> _loadBranch(BranchFigures b, int gen) async {
    try {
      final key = await _shop.keyFor(b.branch.id);
      if (gen != _gen) return;
      if (key == null) {
        b.state = BranchState.locked;
        notifyListeners();
        return;
      }
      final api = _session.apiFor(b.branch.id);
      for (final table in whole) {
        await _readWhole(api, key, b, table, gen);
      }
      // Receipts newest first until one is older than the period.
      await _readNewest(api, key, b, 'Receipts', gen,
          far: (got) => got.any((r) => (utcDate(r['ReceiptDate'])?.toLocal().isBefore(_from)) ?? false));
      // A receipt's lines sit just above those of earlier receipts: read back until lines of receipts before the period show.
      int? low;
      b.rows['Receipts']!.forEach((id, r) {
        final d = utcDate(r['ReceiptDate'])?.toLocal();
        if (d != null && !d.isBefore(_from) && d.isBefore(_end) && (low == null || id < low!)) low = id;
      });
      if (low != null) {
        await _readNewest(api, key, b, 'ReceiptItems', gen, far: (got) => got.any((l) {
              final rid = toNum(l['ReceiptId']).toInt();
              return rid > 0 && rid < low! - _slack;
            }));
      }
      if (gen != _gen) return;
      b.state = BranchState.ok;
    } on RowDecryptException {
      if (gen == _gen) b.state = BranchState.locked; // the key this phone holds no longer opens it: its recovery code again
    } on _Stale {
      return;
    } catch (e) {
      if (gen != _gen) return;
      b.state = BranchState.failed;
      b.error = e;
      if (e is ApiException && e.isUnauthorized) unawaited(_session.handleUnauthorized());
    }
    notifyListeners();
  }

  Future<void> _readWhole(OwnerApi api, ShopKey key, BranchFigures b, String table, int gen) async {
    String? cursor;
    while (true) {
      final RowPage page;
      try {
        page = await api.rows(table, cursor: cursor, limit: 1000);
      } on ApiException catch (e) {
        if (e.status == 403) return; // this login may not read that table
        rethrow;
      }
      if (gen != _gen) throw _Stale();
      await _open(key, b, table, page.rows);
      if (page.asOf != null) b.asOf = page.asOf;
      if (!page.hasMore) return;
      cursor = page.nextCursor;
    }
  }

  Future<void> _readNewest(OwnerApi api, ShopKey key, BranchFigures b, String table, int gen,
      {required bool Function(List<ShopRow> got) far}) async {
    int? before;
    while (true) {
      final RowPage page;
      try {
        page = await api.newestRows(table, before: before);
      } on ApiException catch (e) {
        if (e.status == 403) return;
        rethrow;
      }
      if (gen != _gen) throw _Stale();
      final got = await _open(key, b, table, page.rows);
      if (page.asOf != null) b.asOf = page.asOf;
      if (!page.hasMore || got.isEmpty || far(got)) return;
      before = page.nextBefore;
    }
  }

  Future<List<ShopRow>> _open(ShopKey key, BranchFigures b, String table, List<({int id, String payload})> rows) async {
    final keep = kept[table]!;
    final out = <ShopRow>[];
    for (final r in rows) {
      final plain = await key.decryptRow(table, r.id, r.payload);
      final row = {for (final c in keep) c: plain[c]};
      b.rows[table]![r.id] = row;
      out.add(row);
    }
    return out;
  }

  /// Forget everything read (sign-out, or the phone was locked).
  void reset() {
    _gen++;
    branches = const [];
    notifyListeners();
  }

  // ---- adding up ----

  bool _inPeriod(DateTime? d) => d != null && !d.isBefore(_from) && d.isBefore(_end);

  BranchSums sumsOf(BranchFigures b) {
    final cur = b.currencies;
    final s = BranchSums(b, cur.main);
    for (final e in b.live('Receipts')) {
      final r = e.value;
      if (flag(r['IsVoid']) || !_inPeriod(utcDate(r['ReceiptDate'])?.toLocal())) continue;
      final cid = _int(r['CurrencyId']);
      final amount = toNum(r['TotalAmount']);
      s.receipts++;
      s.receiptCurrency[e.key] = cid;
      s.sales += cur.toMain(amount, cid);
      final c = cur.of(cid);
      if (c != cur.main) s.other[c.notation] = (s.other[c.notation] ?? 0) + amount;
    }
    for (final e in b.live('Expenses')) {
      final x = e.value;
      final status = '${x['Status']}';
      if (status == '1' || status == 'Cancelled' || !_inPeriod(calendarDay(x['ExpenseDate']))) continue;
      s.expenses += cur.toMain(toNum(x['Amount']), _int(x['CurrencyId']));
    }
    for (final e in b.live('Customers')) {
      final owed = toNum(e.value['Balance']);
      if (owed > 0) s.owed += owed;
    }
    return s;
  }

  /// One sum per main currency (one, unless branches keep their books in different ones).
  static List<MoneySum> addUp(List<BranchSums> list, double Function(BranchSums s) pick) {
    final by = <String, MoneySum>{};
    for (final s in list) {
      by.putIfAbsent(s.main.key, () => MoneySum(s.main)).amount += pick(s);
    }
    return by.values.toList();
  }

  /// What sold in the period: one row per barcode with each branch's quantity, and the lines without a barcode by branch.
  ({List<SoldRow> rows, List<LooseRow> loose}) sold(List<BranchSums> sums) {
    final map = <String, SoldRow>{};
    final loose = <LooseRow>[];
    for (final s in sums) {
      final b = s.figures;
      final cur = b.currencies;
      final products = b.rows['Products']!;
      final mine = <String, LooseRow>{};
      for (final e in b.live('ReceiptItems')) {
        final l = e.value;
        final rid = _int(l['ReceiptId']);
        if (rid == null || !s.receiptCurrency.containsKey(rid)) continue;
        final p = products[_int(l['ProductId'])];
        var barcode = text(l['ProductBarcode']).trim();
        if (barcode.isEmpty && p != null) barcode = text(p['Barcode']).trim();
        final quantity = toNum(l['Quantity']);
        final amount = cur.toMain(toNum(l['LineTotal']), s.receiptCurrency[rid]);
        if (barcode.isEmpty) {
          final name = text(l['ProductName']);
          final x = mine.putIfAbsent(name, () => LooseRow(b.branch.name, name, s.main));
          x.quantity += quantity;
          x.amount += amount;
          continue;
        }
        final m = map.putIfAbsent(barcode, () => SoldRow(barcode, text(l['ProductName'])));
        m.at[b.branch.id] = (m.at[b.branch.id] ?? 0) + quantity;
        m.amounts.putIfAbsent(s.main.key, () => MoneySum(s.main)).amount += amount;
      }
      loose.addAll(mine.values);
    }
    final rows = map.values.toList()
      ..sort((a, b) {
        final byAmount = b.sortAmount.compareTo(a.sortAmount);
        return byAmount != 0 ? byAmount : a.name.compareTo(b.name);
      });
    loose.sort((a, b) => b.amount.compareTo(a.amount));
    return (rows: rows, loose: loose);
  }

  /// Every active product: one row per barcode with each branch's stock and price; those without a barcode by branch.
  ({List<StockRow> rows, List<LooseStock> loose}) stock() {
    final map = <String, StockRow>{};
    final loose = <LooseStock>[];
    for (final b in ready) {
      final cur = b.currencies;
      for (final e in b.live('Products')) {
        final p = e.value;
        if (!flag(p['IsActive'])) continue;
        final q = toNum(p['StockQuantity']);
        final min = p['MinimumStock'] == null ? null : toNum(p['MinimumStock']);
        final at = BranchStock(
          quantity: q,
          unit: text(p['Unit']),
          price: toNum(p['SellingPrice']),
          currency: cur.of(_int(p['CurrencyId'])),
          level: q <= 0 ? 0 : (min != null && min > 0 && q <= min ? 1 : 2),
        );
        final barcode = text(p['Barcode']).trim();
        if (barcode.isEmpty) {
          loose.add(LooseStock(b.branch.name, text(p['Name']), at));
          continue;
        }
        final m = map.putIfAbsent(barcode, () => StockRow(barcode, text(p['Name'])));
        final had = m.at[b.branch.id];
        m.at[b.branch.id] = had == null
            ? at
            : BranchStock(quantity: had.quantity + q, unit: had.unit, price: had.price, currency: had.currency, level: had.level < at.level ? had.level : at.level);
      }
    }
    final rows = map.values.toList()..sort((a, b) => a.name.toLowerCase().compareTo(b.name.toLowerCase()));
    loose.sort((a, b) {
      final byBranch = a.branch.compareTo(b.branch);
      return byBranch != 0 ? byBranch : a.name.compareTo(b.name);
    });
    return (rows: rows, loose: loose);
  }

  /// Batches still in stock that have expired or expire within 30 days, at every branch, soonest first.
  List<ExpiryRow> expiry() {
    final now = _clock();
    final today = DateTime(now.year, now.month, now.day);
    final until = DateTime(today.year, today.month, today.day + 30);
    final out = <ExpiryRow>[];
    for (final b in ready) {
      final products = b.rows['Products']!;
      for (final e in b.live('ProductBatches')) {
        final x = e.value;
        final when = calendarDay(x['ExpiryDate']);
        final q = toNum(x['Quantity']);
        final p = products[_int(x['ProductId'])];
        if (when == null || q <= 0 || when.isAfter(until) || (p != null && flag(p['IsDeleted']))) continue;
        out.add(ExpiryRow(
          when: when,
          days: (when.difference(today).inHours / 24).round(), // a summer-time day is 23 or 25 hours
          branch: b.branch.name,
          name: p == null ? '#${x['ProductId']}' : text(p['Name']),
          barcode: p == null ? '' : text(p['Barcode']),
          quantity: q,
          unit: p == null ? '' : text(p['Unit']),
        ));
      }
    }
    out.sort((a, b) {
      final byDay = a.when.compareTo(b.when);
      return byDay != 0 ? byDay : a.name.compareTo(b.name);
    });
    return out;
  }
}

class _Stale implements Exception {}

int? _int(Object? v) => v == null ? null : (v is num ? v.toInt() : int.tryParse('$v'));

/// A calendar day the shop PC stored ("2026-12-20 00:00:00"): the day as written, not moved by the time zone.
DateTime? calendarDay(Object? v) {
  final m = RegExp(r'^(\d{4})-(\d{2})-(\d{2})').firstMatch(text(v));
  return m == null ? null : DateTime(int.parse(m[1]!), int.parse(m[2]!), int.parse(m[3]!));
}

enum Period { today, yesterday, week, month, picked }

enum BranchState { loading, ok, locked, failed }

/// One branch's rows for the period, read with its own key.
class BranchFigures {
  BranchFigures(this.branch) : lastSeen = branch.lastSeen;

  final Branch branch;
  BranchState state = BranchState.loading;
  Object? error;
  DateTime? lastSeen;
  DateTime? asOf;
  final Map<String, Map<int, ShopRow>> rows = {for (final t in AllBranches.kept.keys) t: {}};

  Iterable<MapEntry<int, ShopRow>> live(String table) => rows[table]!.entries.where((e) => !flag(e.value['IsDeleted']));

  BranchCurrencies get currencies => _currencies ??= BranchCurrencies(this);
  BranchCurrencies? _currencies;
}

class Cur {
  const Cur(this.id, this.code, this.notation, this.rate);
  final int? id;
  final String code;
  final String notation;

  /// Units of this currency for one dollar.
  final double rate;

  /// What sums are grouped by.
  String get key => code.isEmpty ? notation : code;
}

/// A branch's currencies, to bring any amount into its main one at its own rates.
class BranchCurrencies {
  BranchCurrencies(BranchFigures b) {
    Cur? found;
    for (final e in b.live('Currencies')) {
      final r = e.value;
      final notation = text(r['Notation']).isEmpty ? text(r['Code']) : text(r['Notation']);
      final c = Cur(e.key, text(r['Code']), notation, toNum(r['RateToUSD']));
      _by[e.key] = c;
      if (flag(r['IsDefault'])) found = c;
    }
    main = found ?? (_by.isEmpty ? const Cur(null, '', '', 1) : _by.values.first);
  }

  final Map<int, Cur> _by = {};
  late final Cur main;

  Cur of(int? id) => _by[id] ?? main;

  double toMain(double amount, int? id) {
    final c = of(id);
    if (identical(c, main) || !(c.rate > 0) || !(main.rate > 0)) return amount;
    return amount / c.rate * main.rate;
  }
}

class BranchSums {
  BranchSums(this.figures, this.main);
  final BranchFigures figures;
  final Cur main;
  double sales = 0;
  int receipts = 0;
  double expenses = 0;
  double owed = 0;

  /// Sales taken in a currency other than the main one, as taken (already counted in [sales] at the branch's rate).
  final Map<String, double> other = {};

  /// Receipt id -> its currency, for the receipts in the period.
  final Map<int, int?> receiptCurrency = {};
}

class MoneySum {
  MoneySum(this.currency);
  final Cur currency;
  double amount = 0;
}

class SoldRow {
  SoldRow(this.barcode, this.name);
  final String barcode;
  final String name;

  /// Branch id -> quantity sold.
  final Map<String, double> at = {};
  final Map<String, MoneySum> amounts = {};

  double get quantity => at.values.fold(0, (a, b) => a + b);
  double get sortAmount => amounts.values.fold(0, (a, b) => a + b.amount);
}

class LooseRow {
  LooseRow(this.branch, this.name, this.currency);
  final String branch;
  final String name;
  final Cur currency;
  double quantity = 0;
  double amount = 0;
}

class BranchStock {
  const BranchStock({required this.quantity, required this.unit, required this.price, required this.currency, required this.level});
  final double quantity;
  final String unit;
  final double price;
  final Cur currency;

  /// 0 out, 1 low, 2 fine.
  final int level;
}

class StockRow {
  StockRow(this.barcode, this.name);
  final String barcode;
  final String name;
  final Map<String, BranchStock> at = {};

  double get quantity => at.values.fold(0, (a, b) => a + b.quantity);
  String get unit => at.values.map((s) => s.unit).firstWhere((u) => u.isNotEmpty, orElse: () => '');
  bool get low => at.values.any((s) => s.level < 2);
  bool get pricesDiffer => {for (final s in at.values) '${s.currency.key}:${s.price.toStringAsFixed(2)}'}.length > 1;
}

class LooseStock {
  const LooseStock(this.branch, this.name, this.at);
  final String branch;
  final String name;
  final BranchStock at;
}

class ExpiryRow {
  const ExpiryRow({required this.when, required this.days, required this.branch, required this.name, required this.barcode, required this.quantity, required this.unit});
  final DateTime when;

  /// Days from today; negative once expired.
  final int days;
  final String branch;
  final String name;
  final String barcode;
  final double quantity;
  final String unit;
}
