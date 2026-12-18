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
    'Currencies': {'Code', 'Notation', 'IsDefault', 'IsActive', 'RateToUSD', 'IsDeleted'},
    'Products': {'Name', 'Barcode', 'StockQuantity', 'MinimumStock', 'SellingPrice', 'CurrencyId', 'Unit', 'IsActive', 'IsDeleted'},
    'Customers': {'Balance', 'IsDeleted'},
    'ProductBatches': {'ProductId', 'ExpiryDate', 'Quantity', 'IsDeleted'},
    'Expenses': {'ExpenseDate', 'Amount', 'CurrencyId', 'Status', 'VatAmount', 'VatAmountLbp', 'LbpRate', 'IsDeleted'},
    'StoreSettings': {'VatRegistered'},
    'VatFilings': {'PeriodTo', 'ReopenedAt', 'IsDeleted'},
    'Purchases': {'PurchaseDate', 'VatMode', 'VatAmount', 'VatAmountLbp', 'Status', 'Total', 'CurrencyId', 'LbpRate', 'IsDeleted'},
    'CreditNotes': {'CreditDate', 'ReceiptId', 'CurrencyId', 'TaxAmount', 'TaxAmountLbp', 'IsDeleted'},
    'CreditNoteItems': {'CreditNoteId', 'Amount', 'VatTreatment'},
    'PaymentMethods': {'Name'},
    'Users': {'FirstName', 'LastName', 'Username'},
    'CashDrawerSession': {'UserId', 'OpenedAt', 'ClosedAt', 'IsOpen', 'OpeningCash', 'ExpectedCash', 'ActualCash', 'IsDeleted'},
    'CashDrawerCounts': {'CashDrawerSessionId', 'CurrencyId', 'Opening', 'Expected', 'Actual'},
    'CashDrop': {'CashDrawerSessionId', 'Amount', 'CurrencyId', 'CurrencyAmount', 'IsDeleted'},
    'Receipts': {'ReceiptDate', 'TotalAmount', 'CurrencyId', 'IsVoid', 'IsDeleted', 'TaxIncluded', 'TaxAmount', 'TaxAmountLbp', 'LbpRate', 'OrderId', 'PaymentMethodId'},
    'ReceiptItems': {'ReceiptId', 'ProductId', 'ProductName', 'ProductBarcode', 'Quantity', 'Unit', 'LineTotal', 'VatTreatment', 'IsDeleted'},
    'Orders': {'CashDrawerSessionId', 'Status', 'CurrencyId', 'TotalAmount', 'OrderDate', 'IsDeleted'},
    'ReceiptPayments': {'ReceiptId', 'PaymentMethodId', 'Amount', 'IsDeleted'},
    'ReceiptCash': {'ReceiptId', 'CurrencyId', 'Received', 'ChangeGiven'},
  };

  /// Read whole. Receipts and their lines are read newest first, only back to the start of the period (or of an open drawer, for
  /// the cash it should hold).
  static const whole = [
    'Currencies', 'Products', 'Customers', 'ProductBatches', 'Expenses', 'StoreSettings', 'VatFilings', 'Purchases', 'CreditNotes',
    'CreditNoteItems', 'PaymentMethods', 'Users', 'CashDrawerSession', 'CashDrawerCounts', 'CashDrop',
  ];

  /// A drawer left open longer than this is named, not worked out: it would mean reading that far back on every visit.
  static const drawerDays = 31;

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
      case Period.quarter:
        from = DateTime(today.year, (today.month - 1) ~/ 3 * 3 + 1, 1);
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
      // Receipts newest first until one is older than the period, or than the oldest open drawer.
      final opened = openFrom(b);
      final back = opened != null && opened.isBefore(_from) ? opened : _from;
      await _readNewest(api, key, b, 'Receipts', gen,
          far: (got) => got.any((r) => (utcDate(r['ReceiptDate'])?.toLocal().isBefore(back)) ?? false));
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
      // An open drawer: its sales, how each was paid and which notes changed hands, back to when it was opened.
      if (opened != null) {
        await _readNewest(api, key, b, 'Orders', gen,
            far: (got) => got.any((o) => (utcDate(o['OrderDate'])?.toLocal().isBefore(opened)) ?? false));
        int? first;
        b.rows['Receipts']!.forEach((id, r) {
          final d = utcDate(r['ReceiptDate'])?.toLocal();
          if (d != null && !d.isBefore(opened) && (first == null || id < first!)) first = id;
        });
        if (first != null) {
          bool far(List<ShopRow> got) => got.any((x) {
                final rid = toNum(x['ReceiptId']).toInt();
                return rid > 0 && rid < first! - _slack;
              });
          await _readNewest(api, key, b, 'ReceiptPayments', gen, far: far);
          await _readNewest(api, key, b, 'ReceiptCash', gen, far: far);
        }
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
      if (_cancelled(x['Status']) || !_inPeriod(utcDate(x['ExpenseDate'])?.toLocal())) continue;
      s.expenses += cur.toMain(toNum(x['Amount']), _int(x['CurrencyId']));
    }
    for (final e in b.live('Customers')) {
      final owed = toNum(e.value['Balance']);
      if (owed > 0) s.owed += owed;
    }
    return s;
  }

  /// Sales over the period, stacked by branch: by hour for one day, by day up to 92 days, by week past that. The same receipts as
  /// [sumsOf] (not void, in the period, in the branch's main currency), so the bars add up to the Sales figure. One group per main
  /// currency. A branch keeps its colour by its place in the branch list; past eight branches the eighth onward share one bar.
  SalesChart salesChart() {
    final days = DateTime(_end.year, _end.month, _end.day).difference(_from).inHours / 24;
    final ChartStep step;
    final buckets = <ChartBucket>[];
    if (days <= 1.5) {
      step = ChartStep.hour;
      for (var h = 0; h < 24; h++) {
        buckets.add(ChartBucket(DateTime(_from.year, _from.month, _from.day, h), DateTime(_from.year, _from.month, _from.day, h + 1), hour: h));
      }
    } else {
      final n = days > 92.5 ? 7 : 1;
      step = n == 7 ? ChartStep.week : ChartStep.day;
      for (var d = _from; d.isBefore(_end);) {
        var e = DateTime(d.year, d.month, d.day + n);
        if (e.isAfter(_end)) e = _end;
        buckets.add(ChartBucket(d, e));
        d = e;
      }
    }
    int find(DateTime d) {
      var lo = 0, hi = buckets.length - 1;
      while (lo <= hi) {
        final m = (lo + hi) >> 1;
        if (d.isBefore(buckets[m].from)) {
          hi = m - 1;
        } else if (!d.isBefore(buckets[m].end)) {
          lo = m + 1;
        } else {
          return m;
        }
      }
      return -1;
    }

    final many = branches.length > 8;
    final groups = <String, ChartGroup>{};
    for (final b in ready) {
      final cur = b.currencies;
      final slot = branches.indexOf(b);
      final g = groups.putIfAbsent(cur.main.key, () => ChartGroup(cur.main));
      final v = List<double>.filled(buckets.length, 0, growable: true);
      for (final e in b.live('Receipts')) {
        final r = e.value;
        final d = utcDate(r['ReceiptDate'])?.toLocal();
        if (flag(r['IsVoid']) || !_inPeriod(d)) continue;
        final i = find(d!);
        if (i >= 0) v[i] += cur.toMain(toNum(r['TotalAmount']), _int(r['CurrencyId']));
      }
      if (many && slot >= 7) {
        final other = g.series.where((s) => s.slot < 0).firstOrNull;
        if (other != null) {
          for (var i = 0; i < v.length; i++) {
            other.values[i] += v[i];
          }
          continue;
        }
        g.series.add(ChartSeries(null, -1, v));
      } else {
        g.series.add(ChartSeries(b.branch.name, slot, v));
      }
    }
    var from = 0, to = buckets.length - 1;
    if (step == ChartStep.hour) {
      // The shop's day, widened to any hour that sold.
      bool sold(int i) => groups.values.any((g) => g.series.any((s) => s.values[i] > 0));
      final hits = [for (var i = 0; i < buckets.length; i++) if (sold(i)) i];
      from = hits.isEmpty || hits.first > 8 ? 8 : hits.first;
      to = hits.isEmpty || hits.last < 20 ? 20 : hits.last;
    }
    for (final g in groups.values) {
      g.series.sort((a, b) => (a.slot < 0 ? 1 << 20 : a.slot).compareTo(b.slot < 0 ? 1 << 20 : b.slot));
      for (final s in g.series) {
        s.values.removeRange(to + 1, s.values.length);
        s.values.removeRange(0, from);
      }
    }
    return SalesChart(step, buckets.sublist(from, to + 1), groups.values.toList());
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

  // ---- cash and VAT ----
  // Both follow each branch's POS: the drawer the way CashDrawerService works it out (opening cash, plus cash sales, less cash taken
  // out, each currency on its own), and VAT the way the VAT return adds it up (each document's own LBP figure, saved on its day).

  /// The drawers open now, the newest per cashier: an older open one of the same cashier is a shift its PC never closed.
  List<({int id, ShopRow row, DateTime at})> openDrawers(BranchFigures b) {
    final by = <String, ({int id, ShopRow row, DateTime at})>{};
    for (final e in b.live('CashDrawerSession')) {
      final s = e.value;
      if (!flag(s['IsOpen'])) continue;
      final user = '${s['UserId']}';
      final at = utcDate(s['OpenedAt'])?.toLocal() ?? DateTime(2000);
      final had = by[user];
      if (had == null || had.at.isBefore(at)) by[user] = (id: e.key, row: s, at: at);
    }
    return by.values.toList()..sort((a, b) => a.at.compareTo(b.at));
  }

  DateTime get _drawerCutoff => _clock().subtract(const Duration(days: drawerDays));

  /// How far back the sales must be read for the open drawers; null when none is open (or each was opened too long ago).
  DateTime? openFrom(BranchFigures b) {
    final cut = _drawerCutoff;
    DateTime? oldest;
    for (final o in openDrawers(b)) {
      if (!o.at.isBefore(cut) && (oldest == null || o.at.isBefore(oldest))) oldest = o.at;
    }
    return oldest;
  }

  /// One branch's cash: what each open drawer should hold now, and how the shifts closed in the period were counted.
  BranchCash cashOf(BranchFigures b) {
    final cur = b.currencies;
    final mainId = cur.main.id ?? 0;
    final cut = _drawerCutoff;
    final known = {for (final e in b.live('Currencies')) e.key};
    int idOrMain(Object? id) {
      final i = _int(id);
      return i != null && known.contains(i) ? i : mainId;
    }

    // What a drawer is counted in: the main currency, then dollars and pounds (DrawerMoney.Kept).
    final kept = [
      for (final e in b.live('Currencies'))
        if (flag(e.value['IsDefault']) ||
            ((e.value['IsActive'] == null || flag(e.value['IsActive'])) && const {'USD', 'LBP'}.contains(text(e.value['Code']))))
          e.key,
    ];
    Map<int, List<MapEntry<int, ShopRow>>> group(String table, String column) {
      final by = <int, List<MapEntry<int, ShopRow>>>{};
      for (final e in b.live(table)) {
        final k = _int(e.value[column]);
        if (k != null) (by[k] ??= []).add(e);
      }
      return by;
    }

    final counts = group('CashDrawerCounts', 'CashDrawerSessionId');
    final drops = group('CashDrop', 'CashDrawerSessionId');
    final receiptsOf = group('Receipts', 'OrderId');
    final paysOf = group('ReceiptPayments', 'ReceiptId');
    final notesOf = group('ReceiptCash', 'ReceiptId');
    String methodOf(Object? id) => text(b.rows['PaymentMethods']![_int(id)]?['Name']);
    final sold = <int, List<MapEntry<int, ShopRow>>>{};
    for (final e in b.live('Orders')) {
      final sid = _int(e.value['CashDrawerSessionId']);
      final status = _int(e.value['Status']);
      if (sid != null && status != 4 && status != 5) (sold[sid] ??= []).add(e); // cancelled and returned sales were handed back
    }
    // The newest of an order's receipts that has rows in [by]: the newest receipt speaks for the order.
    int? newestIn(List<MapEntry<int, ShopRow>> receipts, [Map<int, Object>? by]) {
      int? best;
      for (final r in receipts) {
        if ((by == null || by.containsKey(r.key)) && (best == null || r.key > best)) best = r.key;
      }
      return best;
    }

    void add(Map<int, double> into, int id, double v) => into[id] = (into[id] ?? 0) + v;

    final open = <OpenDrawer>[];
    for (final o in openDrawers(b)) {
      final who = _person(b, o.row['UserId']);
      if (o.at.isBefore(cut)) {
        open.add(OpenDrawer(who, o.at, const [], tooOld: true));
        continue;
      }
      final notes = <int, double>{};
      for (final e in sold[o.id] ?? const <MapEntry<int, ShopRow>>[]) {
        final order = e.value;
        final receipts = receiptsOf[e.key] ?? const <MapEntry<int, ShopRow>>[];
        final last = newestIn(receipts), payR = newestIn(receipts, paysOf), cashR = newestIn(receipts, notesOf);
        // Cash a sale did not say the notes of stayed in its own currency; the notes it did say are added below.
        void put(String method, double amount) {
          if (paymentKind(method) == 'cash' && cashR == null) add(notes, idOrMain(order['CurrencyId']), amount);
        }

        final parts = payR == null ? null : paysOf[payR];
        if (parts != null && parts.length > 1) {
          for (final p in parts) {
            put(methodOf(p.value['PaymentMethodId']), toNum(p.value['Amount']));
          }
        } else {
          put(last == null ? '' : methodOf(b.rows['Receipts']![last]!['PaymentMethodId']), toNum(order['TotalAmount']));
        }
        if (cashR != null) {
          for (final c in notesOf[cashR]!) {
            add(notes, idOrMain(c.value['CurrencyId']), toNum(c.value['Received']) - toNum(c.value['ChangeGiven']));
          }
        }
      }
      final opening = <int, double>{};
      if (counts[o.id] != null) {
        for (final c in counts[o.id]!) {
          opening[_int(c.value['CurrencyId']) ?? mainId] = toNum(c.value['Opening']);
        }
      } else {
        opening[mainId] = toNum(o.row['OpeningCash']);
      }
      final out = <int, double>{};
      for (final d in drops[o.id] ?? const <MapEntry<int, ShopRow>>[]) {
        final v = d.value;
        add(out, idOrMain(v['CurrencyId']), v['CurrencyAmount'] != null ? toNum(v['CurrencyAmount']) : toNum(v['Amount']));
      }
      final ids = {...kept, ...opening.keys, ...notes.keys, ...out.keys, mainId};
      open.add(OpenDrawer(who, o.at, _parts({for (final id in ids) id: (opening[id] ?? 0) + (notes[id] ?? 0) - (out[id] ?? 0)}, cur)));
    }

    // Shifts closed in the period: the figures the POS stored when it closed them.
    var shifts = 0, off = 0;
    final expected = <int, double>{}, counted = <int, double>{}, diff = <int, double>{};
    for (final e in b.live('CashDrawerSession')) {
      final s = e.value;
      if (flag(s['IsOpen']) || !_inPeriod(utcDate(s['ClosedAt'])?.toLocal())) continue;
      shifts++;
      final rows = counts[e.key] != null
          ? [
              for (final c in counts[e.key]!)
                (
                  id: idOrMain(c.value['CurrencyId']),
                  expected: c.value['Expected'] != null ? toNum(c.value['Expected']) : toNum(c.value['Opening']),
                  actual: c.value['Actual'] == null ? null : toNum(c.value['Actual']),
                ),
            ]
          : [
              (
                id: mainId,
                expected: s['ExpectedCash'] != null ? toNum(s['ExpectedCash']) : toNum(s['OpeningCash']),
                actual: s['ActualCash'] == null ? null : toNum(s['ActualCash']),
              ),
            ];
      var isOff = false;
      for (final r in rows) {
        add(expected, r.id, r.expected);
        final actual = r.actual;
        if (actual == null) continue;
        add(counted, r.id, actual);
        add(diff, r.id, actual - r.expected);
        if ((actual - r.expected).abs() > 0.009) isOff = true;
      }
      if (isOff) off++;
    }
    return BranchCash(b, open, shifts, off, _parts(expected, cur), _parts(counted, cur), _parts(diff, cur));
  }

  /// Amounts by currency, the main currency first.
  static List<MoneySum> _parts(Map<int, double> by, BranchCurrencies cur) {
    final mainId = cur.main.id ?? 0;
    final ids = by.keys.toList()
      ..sort((a, b) {
        final am = a == mainId ? 0 : 1, bm = b == mainId ? 0 : 1;
        return am != bm ? am - bm : a - b;
      });
    return [for (final id in ids) MoneySum(cur.of(id))..amount = by[id]!];
  }

  /// Adds lists of amounts by currency code, so dollars at one branch add to dollars at another without any exchange rate.
  static List<MoneySum> sumParts(Iterable<List<MoneySum>> lists) {
    final by = <String, MoneySum>{};
    for (final l in lists) {
      for (final p in l) {
        by.putIfAbsent(p.currency.key, () => MoneySum(p.currency)).amount += p.amount;
      }
    }
    return by.values.toList();
  }

  /// Leaves out currencies with nothing in them, keeping one so the figure never disappears.
  static List<MoneySum> nonZero(List<MoneySum> parts) {
    final some = parts.where((p) => p.amount.abs() > 0.0049).toList();
    return some.isNotEmpty ? some : parts.take(1).toList();
  }

  /// One branch's VAT for the period, in Lebanese pounds as each document saved them (VatReturnService on the POS).
  BranchVat vatOf(BranchFigures b) {
    final settings = b.live('StoreSettings').firstOrNull;
    final v = BranchVat(b, settings == null ? null : flag(settings.value['VatRegistered']));
    for (final e in b.live('Receipts')) {
      final r = e.value;
      if (!flag(r['TaxIncluded']) || flag(r['IsVoid']) || !_inPeriod(utcDate(r['ReceiptDate'])?.toLocal())) continue;
      if (r['TaxAmountLbp'] != null) {
        v.sales += toNum(r['TaxAmountLbp']);
      } else if (toNum(r['TaxAmount']) != 0) {
        v.missing++;
      }
    }
    for (final e in b.live('CreditNotes')) {
      final n = e.value;
      if (!_inPeriod(utcDate(n['CreditDate'])?.toLocal())) continue;
      if (n['TaxAmountLbp'] != null) {
        v.returns += toNum(n['TaxAmountLbp']);
      } else if (toNum(n['TaxAmount']) != 0) {
        v.missing++;
      }
    }
    for (final e in b.live('Purchases')) {
      final p = e.value;
      if (_vatNone(p['VatMode']) || !_received(p['Status']) || !_inPeriod(utcDate(p['PurchaseDate'])?.toLocal())) continue;
      if (p['VatAmountLbp'] != null) {
        v.purchases += toNum(p['VatAmountLbp']);
      } else if (toNum(p['VatAmount']) != 0) {
        v.missing++;
      }
    }
    for (final e in b.live('Expenses')) {
      final x = e.value;
      if (toNum(x['VatAmount']) == 0 || _cancelled(x['Status']) || !_inPeriod(utcDate(x['ExpenseDate'])?.toLocal())) continue;
      if (x['VatAmountLbp'] != null) {
        v.expenses += toNum(x['VatAmountLbp']);
      } else {
        v.missing++;
      }
    }
    // The last return still in force: a reopened one no longer locks its days.
    for (final e in b.live('VatFilings')) {
      if (text(e.value['ReopenedAt']).isNotEmpty) continue;
      final d = calendarDay(e.value['PeriodTo']);
      if (d != null && (v.filedTo == null || d.isAfter(v.filedTo!))) v.filedTo = d;
    }
    _form(b, v);
    return v;
  }

  /// Column 1 of the branch's declaration (VatForm on the POS): amounts before VAT in whole pounds, each document at its own day's
  /// rate - the rate it saved, else the one its pounds VAT implies, else 1 for pounds, else today's rate.
  void _form(BranchFigures b, BranchVat v) {
    final cur = {for (final e in b.live('Currencies')) e.key: e.value};
    final lbp = cur.values.where((c) => text(c['Code']) == 'LBP' && flag(c['IsActive'])).firstOrNull;
    bool has(Object? x) => x != null && '$x'.isNotEmpty;
    double rateOf(Object? saved, double vat, Object? vatLbp, Object? currencyId) {
      if (has(saved)) return toNum(saved);
      if (vat != 0 && has(vatLbp)) return toNum(vatLbp) / vat;
      final c = cur[_int(currencyId)];
      if (c != null && text(c['Code']) == 'LBP') return 1;
      if (c != null && lbp != null && toNum(c['RateToUSD']) != 0) {
        v.atTodaysRate++;
        return toNum(lbp['RateToUSD']) / toNum(c['RateToUSD']);
      }
      v.withoutLbp++;
      return 0;
    }

    final parts = [0.0, 0.0, 0.0];
    final lines = <int, List<MapEntry<int, ShopRow>>>{};
    for (final e in b.live('ReceiptItems')) {
      final id = _int(e.value['ReceiptId']);
      if (id != null) (lines[id] ??= []).add(e);
    }
    final receipts = b.rows['Receipts']!;
    for (final e in b.live('Receipts')) {
      final r = e.value;
      if (!flag(r['TaxIncluded']) || flag(r['IsVoid']) || !_inPeriod(utcDate(r['ReceiptDate'])?.toLocal())) continue;
      final its = (lines[e.key] ?? [])..sort((a, b) => a.key.compareTo(b.key));
      final tax = toNum(r['TaxAmount']), total = toNum(r['TotalAmount']);
      final paid = [0.0, 0.0, 0.0];
      if (its.isEmpty) {
        paid[0] = total; // lines not read: counted as standard-rated
      } else {
        final gross = its.map((i) => toNum(i.value['LineTotal'])).toList();
        final shares = shareDiscount(gross, gross.fold(0.0, (a, g) => a + g) - total);
        for (var n = 0; n < its.length; n++) {
          paid[vatTreatment(its[n].value['VatTreatment'])] += gross[n] - shares[n];
        }
      }
      final rate = rateOf(r['LbpRate'], tax, r['TaxAmountLbp'], r['CurrencyId']);
      parts[0] += (paid[0] - tax) * rate;
      parts[1] += paid[1] * rate;
      parts[2] += paid[2] * rate;
    }
    final back = <int, List<ShopRow>>{};
    for (final e in b.live('CreditNoteItems')) {
      final id = _int(e.value['CreditNoteId']);
      if (id != null) (back[id] ??= []).add(e.value);
    }
    for (final e in b.live('CreditNotes')) {
      final n = e.value;
      if (!_inPeriod(utcDate(n['CreditDate'])?.toLocal())) continue;
      final its = back[e.key] ?? const <ShopRow>[];
      final sale = receipts[_int(n['ReceiptId'])];
      // Only returns of sales with VAT: their lines say how they were taxed (null on a sale without VAT).
      if (sale != null ? !flag(sale['TaxIncluded']) : !its.any((i) => has(i['VatTreatment']))) continue;
      final amount = [0.0, 0.0, 0.0];
      for (final i in its) {
        amount[vatTreatment(i['VatTreatment'])] += toNum(i['Amount']);
      }
      final tax = toNum(n['TaxAmount']);
      Object? saleRate;
      if (sale != null) {
        saleRate = has(sale['LbpRate'])
            ? sale['LbpRate']
            : toNum(sale['TaxAmount']) != 0 && has(sale['TaxAmountLbp'])
                ? toNum(sale['TaxAmountLbp']) / toNum(sale['TaxAmount'])
                : null;
      }
      final rate = rateOf(saleRate, -tax, has(n['TaxAmountLbp']) ? -toNum(n['TaxAmountLbp']) : null, n['CurrencyId']);
      parts[0] -= (amount[0] - tax) * rate;
      parts[1] -= amount[1] * rate;
      parts[2] -= amount[2] * rate;
    }
    v.box100 = wholePounds(parts[0]);
    v.box130 = wholePounds(parts[1]);
    v.box140 = wholePounds(parts[2]);
    var purchases = 0.0, expenses = 0.0;
    for (final e in b.live('Purchases')) {
      final p = e.value;
      if (!_received(p['Status']) || !_inPeriod(utcDate(p['PurchaseDate'])?.toLocal())) continue;
      purchases += (toNum(p['Total']) - toNum(p['VatAmount'])) * rateOf(p['LbpRate'], toNum(p['VatAmount']), p['VatAmountLbp'], p['CurrencyId']);
    }
    for (final e in b.live('Expenses')) {
      final x = e.value;
      if (_cancelled(x['Status']) || !_inPeriod(utcDate(x['ExpenseDate'])?.toLocal())) continue;
      expenses += (toNum(x['Amount']) - toNum(x['VatAmount'])) * rateOf(x['LbpRate'], toNum(x['VatAmount']), x['VatAmountLbp'], x['CurrencyId']);
    }
    v.box200 = wholePounds(purchases);
    v.box210 = wholePounds(expenses);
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

/// How a line is taxed: 0 standard, 1 zero-rated, 2 exempt (null, on a sale without VAT, counts as standard as on the POS).
int vatTreatment(Object? v) {
  if (v == 'ZeroRated') return 1;
  if (v == 'Exempt') return 2;
  final n = _int(v);
  return n == 1 || n == 2 ? n! : 0;
}

double _cents(double n) => n.sign * ((n.abs() * 100 + 1e-7).roundToDouble()) / 100;

/// Whole pounds, halves away from zero (as the POS rounds the declaration).
double wholePounds(double n) => n.sign * (n.abs() + 0.5 + 1e-7).floorToDouble();

/// VatMath.ShareDiscount: a discount split over the lines by what they sell for, cent-rounded, the last line taking what is left.
List<double> shareDiscount(List<double> gross, double discount) {
  final all = gross.fold(0.0, (a, g) => a + g);
  final d = all <= 0 ? 0.0 : (discount < all ? discount : all);
  var shared = 0.0;
  return [
    for (var i = 0; i < gross.length; i++)
      () {
        final s = i == gross.length - 1 ? _cents(d - shared) : (all == 0 ? 0.0 : _cents(d * gross[i] / all));
        shared += s;
        return s;
      }(),
  ];
}

bool _cancelled(Object? v) => '$v' == '1' || v == 'Cancelled';
bool _vatNone(Object? v) => v == null || '$v' == '0' || v == 'None';
bool _received(Object? v) => v == null || '$v' == '0' || v == 'Received';

/// PaymentKinds.Of on the POS: a name with "cash" (or none) is cash, one with "card" is card, anything else (Whish, debt) is other.
String paymentKind(String name) {
  final n = name.toLowerCase();
  return n.trim().isEmpty || n.contains('cash') ? 'cash' : (n.contains('card') ? 'card' : 'other');
}

String _person(BranchFigures b, Object? id) {
  final u = b.rows['Users']![_int(id)];
  if (u == null) return '';
  final name = '${text(u['FirstName'])} ${text(u['LastName'])}'.trim();
  return name.isEmpty ? text(u['Username']) : name;
}

class _Stale implements Exception {}

int? _int(Object? v) => v == null ? null : (v is num ? v.toInt() : int.tryParse('$v'));

/// A calendar day the shop PC stored ("2026-12-20 00:00:00"): the day as written, not moved by the time zone.
DateTime? calendarDay(Object? v) {
  final m = RegExp(r'^(\d{4})-(\d{2})-(\d{2})').firstMatch(text(v));
  return m == null ? null : DateTime(int.parse(m[1]!), int.parse(m[2]!), int.parse(m[3]!));
}

enum Period { today, yesterday, week, month, quarter, picked }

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

/// A drawer open now and the cash it should hold, currency by currency (the main one first).
class OpenDrawer {
  const OpenDrawer(this.cashier, this.since, this.expected, {this.tooOld = false});
  final String cashier;
  final DateTime since;
  final List<MoneySum> expected;

  /// Opened more than [AllBranches.drawerDays] ago: named, not worked out.
  final bool tooOld;
}

class BranchCash {
  BranchCash(this.figures, this.open, this.shifts, this.off, this.expected, this.counted, this.difference);
  final BranchFigures figures;
  final List<OpenDrawer> open;

  /// Shifts closed in the period, and how many of them were counted short or over.
  final int shifts;
  final int off;
  final List<MoneySum> expected;
  final List<MoneySum> counted;

  /// Counted less expected: negative is a shortage.
  final List<MoneySum> difference;

  List<MoneySum> get now => AllBranches.sumParts(open.map((o) => o.expected));
  int get openCount => open.where((o) => !o.tooOld).length;
}

/// A branch's VAT for the period, in Lebanese pounds.
class BranchVat {
  BranchVat(this.figures, this.registered);
  final BranchFigures figures;

  /// Null when the branch's settings were not read.
  final bool? registered;
  double sales = 0;
  double returns = 0;
  double purchases = 0;
  double expenses = 0;

  /// Documents with VAT but no LBP figure (no pounds currency then): left out, as on the POS.
  int missing = 0;

  /// The last day of the latest VAT return filed and not reopened.
  DateTime? filedTo;

  /// Column 1 of the declaration, before VAT, in whole pounds: sales less returns (standard 100, zero-rated 130, exempt 140), every
  /// purchase received (200) and every expense recorded (210), with VAT or without.
  double box100 = 0;
  double box130 = 0;
  double box140 = 0;
  double box200 = 0;
  double box210 = 0;

  /// Documents that saved no rate of their day (today's rate used), and those left out for want of a pounds currency.
  int atTodaysRate = 0;
  int withoutLbp = 0;

  /// Box 100, column 2: VAT on sales less VAT given back on returns.
  double get output => sales - returns;

  /// Before the credit carried in from the last return (box 310).
  double get net => output - purchases - expenses;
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

enum ChartStep { hour, day, week }

/// One bar's span: an hour, a day or a week (the last one may be cut short by the period's end).
class ChartBucket {
  const ChartBucket(this.from, this.end, {this.hour});
  final DateTime from;
  final DateTime end;
  final int? hour;
}

/// A branch's sales per bar. [slot] is its place in the branch list (its colour); -1 for "other branches" past the eighth.
class ChartSeries {
  ChartSeries(this.name, this.slot, this.values);
  final String? name;
  final int slot;
  final List<double> values;
  double get total => values.fold(0, (a, v) => a + v);
}

/// The branches that keep their books in one main currency.
class ChartGroup {
  ChartGroup(this.currency);
  final Cur currency;
  final List<ChartSeries> series = [];
  double at(int i) => series.fold(0, (a, s) => a + s.values[i]);
  List<double> get totals => [for (var i = 0; i < (series.isEmpty ? 0 : series.first.values.length); i++) at(i)];

  /// The bar that sold most, or null when nothing sold.
  int? get best {
    int? b;
    final t = totals;
    for (var i = 0; i < t.length; i++) {
      if (t[i] > 0 && (b == null || t[i] > t[b])) b = i;
    }
    return b;
  }
}

class SalesChart {
  const SalesChart(this.step, this.buckets, this.groups);
  final ChartStep step;
  final List<ChartBucket> buckets;
  final List<ChartGroup> groups;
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
