import 'dart:convert';

import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:nexpos_owner/api/owner_api.dart';
import 'package:nexpos_owner/crypto/login_key.dart';
import 'package:nexpos_owner/crypto/shop_key.dart';
import 'package:nexpos_owner/data/all_branches.dart';
import 'package:nexpos_owner/data/shop_data.dart';
import 'package:nexpos_owner/main.dart';
import 'package:nexpos_owner/screens/all_branches_screen.dart';
import 'package:nexpos_owner/state/app_lock.dart';
import 'package:nexpos_owner/state/notify_settings.dart';
import 'package:nexpos_owner/state/session.dart';
import 'package:shared_preferences/shared_preferences.dart';

import 'support/fake_api.dart';
import 'support/fakes.dart';
import 'support/vectors.dart';

const beirutId = '0d6b1a52-0000-4000-8000-000000000001';
const jouniehId = '0d6b1a52-0000-4000-8000-000000000002';

String utc(DateTime d) => d.toUtc().toIso8601String();
String day(DateTime d) => '${d.year}-${d.month.toString().padLeft(2, '0')}-${d.day.toString().padLeft(2, '0')} 00:00:00';

/// A client with two branches, Beirut and Jounieh, each with its own key, products, prices and sales, as their shop PCs send them.
Future<({FakeApi api, FakeApi beirut, FakeApi jounieh})> twoBranches({Set<String> keyed = const {beirutId, jouniehId}}) async {
  final now = DateTime.now();
  final today = DateTime(now.year, now.month, now.day, 10);
  final beirut = FakeApi();
  final jounieh = FakeApi()..shopKey = ShopKey.parseRecoveryCode(otherShopRecoveryCode)!;
  final api = FakeApi()
    ..isAdmin = true
    ..passwordUnlocks = true
    ..keyedBranches.addAll(keyed);
  api.branchApis.addAll({beirutId: beirut, jouniehId: jounieh});
  api.branchList.addAll([
    Branch(id: beirutId, name: 'Beirut', number: 1, code: '01', lastSeen: now),
    Branch(id: jouniehId, name: 'Jounieh', number: 2, code: '02', lastSeen: now),
  ]);

  for (final (b, milkPrice) in [(beirut, 1.60), (jounieh, 1.75)]) {
    await b.put('Currencies', 1, {'Code': 'USD', 'Notation': r'$', 'IsDefault': true, 'IsActive': true, 'RateToUSD': 1, 'IsDeleted': false});
    await b.put('Currencies', 2, {'Code': 'LBP', 'Notation': 'L.L.', 'IsDefault': false, 'IsActive': true, 'RateToUSD': 89500, 'IsDeleted': false});
    await b.put('Products', 14, {
      'Name': 'Fresh Milk 1L', 'Barcode': '6001000000142', 'StockQuantity': 64, 'MinimumStock': 5, 'SellingPrice': milkPrice,
      'CurrencyId': 1, 'Unit': 'liter', 'IsActive': true, 'IsDeleted': false,
    });
    await b.put('Customers', 1, {'FirstName': 'Maya', 'Balance': 10, 'IsActive': true, 'IsDeleted': false});
    await b.put('Customers', 2, {'FirstName': 'Elias', 'Balance': -5, 'IsActive': true, 'IsDeleted': false});
  }
  await beirut.put('Products', 15, {
    'Name': 'Labneh', 'Barcode': '6001000000150', 'StockQuantity': 2, 'MinimumStock': 5, 'SellingPrice': 3,
    'CurrencyId': 1, 'Unit': 'piece', 'IsActive': true, 'IsDeleted': false,
  });
  await jounieh.put('Products', 16, {
    'Name': 'Village bread', 'Barcode': '', 'StockQuantity': 20, 'SellingPrice': 1, 'CurrencyId': 1, 'Unit': 'piece', 'IsActive': true, 'IsDeleted': false,
  });

  // Beirut: $10, then 179,000 L.L. ($2 at its rate), a voided sale and one from yesterday that do not count today.
  await beirut.put('Receipts', 99, {'ReceiptDate': utc(today.subtract(const Duration(days: 1))), 'TotalAmount': 50, 'CurrencyId': 1, 'IsVoid': false, 'IsDeleted': false});
  await beirut.put('Receipts', 100, {'ReceiptDate': utc(today), 'TotalAmount': 10, 'CurrencyId': 1, 'IsVoid': false, 'IsDeleted': false});
  await beirut.put('Receipts', 101, {'ReceiptDate': utc(today), 'TotalAmount': 179000, 'CurrencyId': 2, 'IsVoid': false, 'IsDeleted': false});
  await beirut.put('Receipts', 102, {'ReceiptDate': utc(today), 'TotalAmount': 5, 'CurrencyId': 1, 'IsVoid': true, 'IsDeleted': false});
  await beirut.put('ReceiptItems', 990, {'ReceiptId': 99, 'ProductId': 14, 'ProductName': 'Fresh Milk 1L', 'ProductBarcode': '6001000000142', 'Quantity': 30, 'LineTotal': 50, 'IsDeleted': false});
  await beirut.put('ReceiptItems', 1000, {'ReceiptId': 100, 'ProductId': 14, 'ProductName': 'Fresh Milk 1L', 'ProductBarcode': '6001000000142', 'Quantity': 2, 'LineTotal': 3.2, 'IsDeleted': false});
  await beirut.put('ReceiptItems', 1001, {'ReceiptId': 101, 'ProductId': 15, 'ProductName': 'Labneh', 'ProductBarcode': '6001000000150', 'Quantity': 1, 'LineTotal': 179000, 'IsDeleted': false});
  await beirut.put('Expenses', 1, {'ExpenseDate': utc(today), 'Amount': 4, 'CurrencyId': 1, 'Status': 0, 'IsDeleted': false});
  await beirut.put('Expenses', 2, {'ExpenseDate': utc(today), 'Amount': 100, 'CurrencyId': 1, 'Status': 1, 'IsDeleted': false});
  await beirut.put('ProductBatches', 1, {'ProductId': 14, 'ExpiryDate': day(today.add(const Duration(days: 3))), 'Quantity': 6, 'IsDeleted': false});

  await jounieh.put('Receipts', 200, {'ReceiptDate': utc(today), 'TotalAmount': 4.5, 'CurrencyId': 1, 'IsVoid': false, 'IsDeleted': false});
  await jounieh.put('ReceiptItems', 2000, {'ReceiptId': 200, 'ProductId': 14, 'ProductName': 'Fresh Milk 1L', 'ProductBarcode': '6001000000142', 'Quantity': 2, 'LineTotal': 3.5, 'IsDeleted': false});
  await jounieh.put('ReceiptItems', 2001, {'ReceiptId': 200, 'ProductId': 16, 'ProductName': 'Village bread', 'ProductBarcode': '', 'Quantity': 1, 'LineTotal': 1, 'IsDeleted': false});
  await jounieh.put('ProductBatches', 1, {'ProductId': 14, 'ExpiryDate': day(today.subtract(const Duration(days: 1))), 'Quantity': 2, 'IsDeleted': false});
  await jounieh.put('ProductBatches', 2, {'ProductId': 14, 'ExpiryDate': day(today.add(const Duration(days: 40))), 'Quantity': 9, 'IsDeleted': false});
  return (api: api, beirut: beirut, jounieh: jounieh);
}

Future<(Session, ShopData, MemoryKeyStore)> signInAs(FakeApi api) async {
  SharedPreferences.setMockInitialValues({});
  final session = Session(prefs: await SharedPreferences.getInstance(), tokens: MemoryTokenStore(), apiFactory: (_, _) => api);
  await session.restore();
  final keys = MemoryKeyStore();
  final shop = ShopData(session, keys);
  await shop.restore();
  await session.signIn(email: 'nadim@bakery.test', password: 'Correct horse 42');
  return (session, shop, keys);
}

Future<void> until(bool Function() done) async {
  for (var i = 0; i < 300 && !done(); i++) {
    await Future<void>.delayed(const Duration(milliseconds: 10));
  }
  expect(done(), isTrue);
}

void main() {
  group('an admin with two branches', () {
    test('signs in once: both branches open, each with its own key, and every read names its branch', () async {
      final c = await twoBranches();
      final (session, shop, keys) = await signInAs(c.api);

      expect(session.isAdmin, isTrue);
      expect(session.multiBranch, isTrue);
      expect(session.branchId, beirutId);
      expect(keys.slots[beirutId]?.toBase64(), c.beirut.shopKey.toBase64());
      expect(keys.slots[jouniehId]?.toBase64(), c.jounieh.shopKey.toBase64());
      expect(keys.value, isNull, reason: 'an admin keeps no key outside a branch');
      expect(shop.hasKeyFor(jouniehId), isTrue);

      await shop.refresh();
      expect(shop.row('Products', 15)?['Name'], 'Labneh');
      expect(c.api.branchesAsked, contains(beirutId));
      expect(c.jounieh.rowRequests, 0, reason: 'only the branch being looked at is read');
    });

    test('switching branch shows that branch\'s own data, read with its own key', () async {
      final c = await twoBranches();
      final (session, shop, _) = await signInAs(c.api);
      await shop.refresh();

      await session.switchBranch(jouniehId);
      await until(() => shop.hasData && shop.row('Products', 16) != null);

      expect(shop.row('Products', 15), isNull, reason: 'Beirut\'s rows are gone');
      expect(shop.row('Products', 14)?['SellingPrice'], 1.75);
      expect(session.branch?.name, 'Jounieh');
    });

    test('a branch not added yet asks for its own recovery code; the key is kept for that branch and left with the cloud', () async {
      final c = await twoBranches(keyed: {beirutId});
      c.api.adminLogin = await LoginKey.derive('Correct horse 42', base64.encode(List.filled(16, 7)), LoginKey.minIterations);
      final (session, shop, keys) = await signInAs(c.api);
      await session.switchBranch(jouniehId);
      await Future<void>.delayed(const Duration(milliseconds: 20));

      expect(shop.hasKey, isFalse);
      expect(await shop.unlock(shopRecoveryCode), Unlock.wrongKey, reason: 'Beirut\'s code does not open Jounieh');
      expect(await shop.unlock(otherShopRecoveryCode), Unlock.ok);

      expect(keys.slots[jouniehId]?.toBase64(), c.jounieh.shopKey.toBase64());
      expect(keys.slots[beirutId]?.toBase64(), c.beirut.shopKey.toBase64(), reason: 'Beirut keeps its own');
      await until(() => c.api.keysPut.isNotEmpty);
      final put = c.api.keysPut.single;
      expect(put.branch, jouniehId);
      expect((await c.api.adminLogin!.unwrap(put.wrappedKey)).toBase64(), c.jounieh.shopKey.toBase64());
    });

    test('locking the data forgets every branch\'s key', () async {
      final c = await twoBranches();
      final (_, shop, keys) = await signInAs(c.api);
      await shop.clear();
      expect(keys.slots, isEmpty);
      expect(shop.hasKeyFor(jouniehId), isFalse);
    });
  });

  test('a branch login never names a branch and keeps its one key as before', () async {
    final api = FakeApi()..passwordUnlocks = true;
    final (session, shop, keys) = await signInAs(api);
    await shop.refresh();
    expect(session.isAdmin, isFalse);
    expect(session.multiBranch, isFalse);
    expect(session.branchId, isNull);
    expect(api.branchesAsked.whereType<String>(), isEmpty);
    expect(keys.value, isNotNull);
  });

  group('all branches', () {
    test('adds up each branch in its own main currency at its own rates', () async {
      final c = await twoBranches();
      final (session, shop, _) = await signInAs(c.api);
      final all = AllBranches(session, shop);
      await all.load();

      expect([for (final b in all.branches) b.state], [BranchState.ok, BranchState.ok]);
      final sums = [for (final b in all.ready) all.sumsOf(b)];
      expect(sums[0].sales, closeTo(12, 1e-9)); // $10 + 179,000 L.L. at 89,500
      expect(sums[0].receipts, 2);
      expect(sums[0].other, {'L.L.': 179000});
      expect(sums[0].expenses, 4, reason: 'a cancelled expense is not counted');
      expect(sums[1].sales, 4.5);
      final total = AllBranches.addUp(sums, (s) => s.sales);
      expect(total.single.amount, closeTo(16.5, 1e-9));
      expect(AllBranches.addUp(sums, (s) => s.owed).single.amount, 20, reason: 'only what customers owe, not credit');
    });

    test('matches products on the barcode only, flags a price that differs and lists expiry at every branch', () async {
      final c = await twoBranches();
      final (session, shop, _) = await signInAs(c.api);
      final all = AllBranches(session, shop);
      await all.load();
      final sums = [for (final b in all.ready) all.sumsOf(b)];

      final sold = all.sold(sums);
      final milk = sold.rows.firstWhere((r) => r.barcode == '6001000000142');
      expect(milk.at, {beirutId: 2, jouniehId: 2}, reason: 'yesterday\'s 30 are not today\'s');
      expect(sold.loose.single.name, 'Village bread');
      expect(sold.loose.single.branch, 'Jounieh');

      final stock = all.stock();
      final milkStock = stock.rows.firstWhere((r) => r.barcode == '6001000000142');
      expect(milkStock.quantity, 128);
      expect(milkStock.pricesDiffer, isTrue);
      expect(stock.rows.firstWhere((r) => r.name == 'Labneh').low, isTrue);
      expect(stock.loose.single.name, 'Village bread');

      final expiry = all.expiry();
      expect([for (final x in expiry) (x.branch, x.days)], [('Jounieh', -1), ('Beirut', 3)], reason: 'the batch in 40 days is not listed');
    });

    test('a branch this phone cannot open is named and left out of the totals', () async {
      final c = await twoBranches(keyed: {beirutId});
      final (session, shop, _) = await signInAs(c.api);
      final all = AllBranches(session, shop);
      await all.load();

      expect(all.branches.last.state, BranchState.locked);
      expect([for (final b in all.ready) b.branch.name], ['Beirut']);
      expect(c.jounieh.rowRequests, 0, reason: 'nothing is read that could not be opened');
    });

    test('works out each open drawer the way the POS does, and the shifts closed in the period', () async {
      final c = await twoBranches();
      final b = c.beirut;
      final now = DateTime.now();
      final today = DateTime(now.year, now.month, now.day, 10);
      for (final (id, name) in [(1, 'Cash'), (2, 'Card'), (3, 'Customer Debt')]) {
        await b.put('PaymentMethods', id, {'Name': name});
      }
      await b.put('Users', 3, {'FirstName': 'Layla', 'LastName': 'Haddad', 'Username': 'layla'});
      await b.put('Users', 4, {'FirstName': 'Sara', 'LastName': 'Khoury', 'Username': 'sara'});
      // Layla's drawer, opened with $100 and 1,000,000 L.L.; an older open one of hers was never closed by its PC.
      await b.put('CashDrawerSession', 9, {'UserId': 3, 'OpenedAt': utc(today.subtract(const Duration(days: 2))), 'IsOpen': true, 'OpeningCash': 500, 'IsDeleted': false});
      await b.put('CashDrawerSession', 10, {'UserId': 3, 'OpenedAt': utc(today.subtract(const Duration(hours: 1))), 'IsOpen': true, 'OpeningCash': 100, 'IsDeleted': false});
      await b.put('CashDrawerCounts', 1, {'CashDrawerSessionId': 10, 'CurrencyId': 1, 'Opening': 100});
      await b.put('CashDrawerCounts', 2, {'CashDrawerSessionId': 10, 'CurrencyId': 2, 'Opening': 1000000});
      // Sara's, open for 40 days: named, not worked out.
      await b.put('CashDrawerSession', 11, {'UserId': 4, 'OpenedAt': utc(today.subtract(const Duration(days: 40))), 'IsOpen': true, 'OpeningCash': 50, 'IsDeleted': false});
      Future<void> sale(int order, int receipt, double total, int currency, int method, {int status = 2}) async {
        await b.put('Orders', order, {'CashDrawerSessionId': 10, 'Status': status, 'CurrencyId': currency, 'TotalAmount': total, 'OrderDate': utc(today), 'IsDeleted': false});
        await b.put('Receipts', receipt, {
          'ReceiptDate': utc(today), 'TotalAmount': total, 'CurrencyId': currency, 'IsVoid': status == 4, 'IsDeleted': false, 'OrderId': order, 'PaymentMethodId': method,
        });
      }

      await sale(500, 110, 10, 1, 1); // cash, notes not said: $10 in
      await sale(501, 111, 179000, 2, 1); // paid with $5, 268,500 L.L. change
      await b.put('ReceiptCash', 1, {'ReceiptId': 111, 'CurrencyId': 1, 'Received': 5, 'ChangeGiven': 0});
      await b.put('ReceiptCash', 2, {'ReceiptId': 111, 'CurrencyId': 2, 'Received': 0, 'ChangeGiven': 268500});
      await sale(502, 112, 7, 1, 2); // card: not in the drawer
      await sale(503, 113, 20, 1, 1); // $12 cash, $8 on the customer's account
      await b.put('ReceiptPayments', 1, {'ReceiptId': 113, 'PaymentMethodId': 1, 'Amount': 12, 'IsDeleted': false});
      await b.put('ReceiptPayments', 2, {'ReceiptId': 113, 'PaymentMethodId': 3, 'Amount': 8, 'IsDeleted': false});
      await sale(504, 114, 50, 1, 1, status: 4); // voided: handed back
      await b.put('CashDrop', 1, {'CashDrawerSessionId': 10, 'Amount': 10, 'IsDeleted': false});
      await b.put('CashDrop', 2, {'CashDrawerSessionId': 10, 'Amount': 1.12, 'CurrencyId': 2, 'CurrencyAmount': 100000, 'IsDeleted': false});
      // Two shifts closed today: one counted $5 short (before per-currency counts), one with 20,000 L.L. over.
      await b.put('CashDrawerSession', 7, {'UserId': 4, 'OpenedAt': utc(today.subtract(const Duration(hours: 3))), 'ClosedAt': utc(today.subtract(const Duration(hours: 2))), 'IsOpen': false, 'OpeningCash': 50, 'ExpectedCash': 80, 'ActualCash': 75, 'IsDeleted': false});
      await b.put('CashDrawerSession', 8, {'UserId': 4, 'OpenedAt': utc(today.subtract(const Duration(hours: 2))), 'ClosedAt': utc(today.subtract(const Duration(hours: 1))), 'IsOpen': false, 'OpeningCash': 40, 'IsDeleted': false});
      await b.put('CashDrawerCounts', 3, {'CashDrawerSessionId': 8, 'CurrencyId': 1, 'Opening': 40, 'Expected': 40, 'Actual': 40});
      await b.put('CashDrawerCounts', 4, {'CashDrawerSessionId': 8, 'CurrencyId': 2, 'Opening': 0, 'Expected': 500000, 'Actual': 520000});

      final (session, shop, _) = await signInAs(c.api);
      final all = AllBranches(session, shop);
      await all.load();
      final beirut = all.cashOf(all.ready.first);
      final jounieh = all.cashOf(all.ready.last);

      expect([for (final o in beirut.open) (o.cashier, o.tooOld)], [('Sara Khoury', true), ('Layla Haddad', false)]);
      expect(beirut.openCount, 1);
      final layla = beirut.open.last.expected;
      expect([for (final p in layla) (p.currency.code, p.amount)], [('USD', 117.0), ('LBP', 631500.0)],
          reason: r'100 + 10 + 5 + 12 - 10 dollars; 1,000,000 - 268,500 change - 100,000 taken out');
      expect(jounieh.open, isEmpty);
      expect([for (final p in AllBranches.sumParts([beirut.now, jounieh.now])) (p.currency.code, p.amount)], [('USD', 117.0), ('LBP', 631500.0)]);

      expect(beirut.shifts, 2);
      expect(beirut.off, 2);
      expect([for (final p in beirut.difference) (p.currency.code, p.amount)], [('USD', -5.0), ('LBP', 20000.0)]);
      expect([for (final p in beirut.counted) (p.currency.code, p.amount)], [('USD', 115.0), ('LBP', 520000.0)]);
    });

    test('adds up VAT in pounds as each branch\'s VAT return does, and says what was filed', () async {
      final c = await twoBranches();
      final b = c.beirut;
      final now = DateTime.now();
      final today = DateTime(now.year, now.month, now.day, 10);
      await b.put('StoreSettings', 1, {'VatRegistered': true});
      await c.jounieh.put('StoreSettings', 1, {'VatRegistered': false});
      Future<void> taxed(int id, double vat, double? lbp, {bool voided = false}) => b.put('Receipts', id, {
            'ReceiptDate': utc(today), 'TotalAmount': 10, 'CurrencyId': 1, 'IsVoid': voided, 'IsDeleted': false,
            'TaxIncluded': true, 'TaxAmount': vat, 'TaxAmountLbp': lbp,
          });
      await taxed(120, 1, 89500);
      await taxed(121, 0.5, null); // no pounds figure: left out and named
      await taxed(122, 1, 50000, voided: true);
      await b.put('CreditNotes', 1, {'CreditDate': utc(today), 'TaxAmount': 0.2, 'TaxAmountLbp': 17900, 'IsDeleted': false});
      await b.put('Purchases', 1, {'PurchaseDate': utc(today), 'VatMode': 1, 'VatAmount': 0.45, 'VatAmountLbp': 40000, 'Status': 0, 'IsDeleted': false});
      await b.put('Purchases', 2, {'PurchaseDate': utc(today), 'VatMode': 0, 'VatAmount': 0, 'Status': 0, 'IsDeleted': false});
      await b.put('Purchases', 3, {'PurchaseDate': utc(today), 'VatMode': 1, 'VatAmount': 1, 'VatAmountLbp': 89500, 'Status': 1, 'IsDeleted': false});
      await b.put('Expenses', 3, {'ExpenseDate': utc(today), 'Amount': 3, 'CurrencyId': 1, 'Status': 0, 'VatAmount': 0.3, 'VatAmountLbp': 26850, 'IsDeleted': false});
      await b.put('Expenses', 4, {'ExpenseDate': utc(today), 'Amount': 3, 'CurrencyId': 1, 'Status': 1, 'VatAmount': 0.3, 'VatAmountLbp': 26850, 'IsDeleted': false});
      await b.put('VatFilings', 1, {'PeriodTo': '2026-09-30 00:00:00', 'IsDeleted': false});
      await b.put('VatFilings', 2, {'PeriodTo': '2026-10-31 00:00:00', 'ReopenedAt': '2026-11-02 08:00:00', 'IsDeleted': false});

      final (session, shop, _) = await signInAs(c.api);
      final all = AllBranches(session, shop);
      await all.load();
      final beirut = all.vatOf(all.ready.first);
      final jounieh = all.vatOf(all.ready.last);

      expect(beirut.registered, isTrue);
      expect(beirut.output, 71600, reason: '89,500 on sales less 17,900 given back on the return');
      expect(beirut.purchases, 40000, reason: 'neither the purchase without VAT nor the cancelled one');
      expect(beirut.expenses, 26850, reason: 'the cancelled expense is not counted');
      expect(beirut.net, 4750);
      expect(beirut.missing, 1);
      expect(beirut.filedTo, DateTime(2026, 9, 30), reason: 'the reopened return no longer counts');
      expect(jounieh.registered, isFalse);
      expect(jounieh.net, 0);
      expect(jounieh.filedTo, isNull);
    });

    test('works out the declaration\'s amounts before VAT as the POS does: discount shared, each document at its own day\'s rate', () async {
      final c = await twoBranches();
      final j = c.jounieh;
      final now = DateTime.now();
      final today = DateTime(now.year, now.month, now.day, 10);
      Future<void> line(int id, int receipt, double total, Object? treatment) => j.put('ReceiptItems', id, {
            'ReceiptId': receipt, 'ProductId': 1, 'ProductName': 'x', 'ProductBarcode': '', 'Quantity': 1, 'LineTotal': total, 'VatTreatment': treatment, 'IsDeleted': false,
          });
      // $20 paid for $22 of lines: the $2 discount is shared 1.09 / 0.45 / 0.46, as the checkout did; the sale saved its rate (90,000).
      await j.put('Receipts', 300, {'ReceiptDate': utc(today), 'TotalAmount': 20, 'CurrencyId': 1, 'IsVoid': false, 'IsDeleted': false,
          'TaxIncluded': true, 'TaxAmount': 1.5, 'TaxAmountLbp': 135000, 'LbpRate': 90000});
      await line(3001, 300, 12, 0);
      await line(3002, 300, 5, 1);
      await line(3003, 300, 5, 'Exempt');
      // A sale in pounds that saved no rate: its pounds VAT says the rate is 1.
      await j.put('Receipts', 301, {'ReceiptDate': utc(today), 'TotalAmount': 111000, 'CurrencyId': 2, 'IsVoid': false, 'IsDeleted': false,
          'TaxIncluded': true, 'TaxAmount': 11000, 'TaxAmountLbp': 11000});
      await line(3011, 301, 111000, null);
      // An exempt dollar sale with no rate and no VAT: today's rate (89,500), and named.
      await j.put('Receipts', 302, {'ReceiptDate': utc(today), 'TotalAmount': 10, 'CurrencyId': 1, 'IsVoid': false, 'IsDeleted': false,
          'TaxIncluded': true, 'TaxAmount': 0});
      await line(3021, 302, 10, 2);
      // A return of the first sale, at that sale's rate; and one of an old sale without VAT, which is not in the declaration.
      await j.put('CreditNotes', 5, {'CreditDate': utc(today), 'ReceiptId': 300, 'CurrencyId': 1, 'TaxAmount': 0.5, 'TaxAmountLbp': 45000, 'IsDeleted': false});
      await j.put('CreditNoteItems', 50, {'CreditNoteId': 5, 'Amount': 5.5, 'VatTreatment': 0});
      await j.put('CreditNotes', 6, {'CreditDate': utc(today), 'ReceiptId': 250, 'CurrencyId': 1, 'TaxAmount': 0, 'IsDeleted': false});
      await j.put('CreditNoteItems', 60, {'CreditNoteId': 6, 'Amount': 3, 'VatTreatment': null});
      // Every purchase received counts, with VAT or without; a cancelled one does not.
      await j.put('Purchases', 1, {'PurchaseDate': utc(today), 'VatMode': 0, 'VatAmount': 0, 'Total': 50, 'CurrencyId': 1, 'LbpRate': 89000, 'Status': 0, 'IsDeleted': false});
      await j.put('Purchases', 2, {'PurchaseDate': utc(today), 'VatMode': 1, 'VatAmount': 11, 'VatAmountLbp': 990000, 'Total': 111, 'CurrencyId': 1, 'Status': 0, 'IsDeleted': false});
      await j.put('Purchases', 3, {'PurchaseDate': utc(today), 'VatMode': 0, 'VatAmount': 0, 'Total': 999, 'CurrencyId': 1, 'Status': 1, 'IsDeleted': false});
      await j.put('Expenses', 1, {'ExpenseDate': utc(today), 'Amount': 2, 'CurrencyId': 1, 'Status': 0, 'VatAmount': 0, 'LbpRate': 89500, 'IsDeleted': false});
      await j.put('Expenses', 2, {'ExpenseDate': utc(today), 'Amount': 7, 'CurrencyId': 1, 'Status': 1, 'VatAmount': 0, 'LbpRate': 89500, 'IsDeleted': false});

      expect(shareDiscount([12, 5, 5], 2), [1.09, 0.45, 0.46]);

      final (session, shop, _) = await signInAs(c.api);
      final all = AllBranches(session, shop);
      await all.load();
      final v = all.vatOf(all.ready.last);

      expect(v.box100, 496900, reason: '(10.91 - 1.50) x 90,000 + 100,000 - (5.50 - 0.50) x 90,000');
      expect(v.box130, 409500, reason: '4.55 x 90,000');
      expect(v.box140, 1303600, reason: '4.54 x 90,000 + 10 x 89,500');
      expect(v.box200, 13450000, reason: '50 x 89,000 + (111 - 11) x 90,000');
      expect(v.box210, 179000);
      expect(v.atTodaysRate, 1);
      expect(v.withoutLbp, 0);
    });

    test('charts the sales by hour, day or week, stacked by branch, adding up to the Sales figure', () async {
      final c = await twoBranches();
      final now = DateTime.now();
      final today = DateTime(now.year, now.month, now.day);
      await c.jounieh.put('Receipts', 201, {'ReceiptDate': utc(today.add(const Duration(hours: 22))), 'TotalAmount': 3, 'CurrencyId': 1, 'IsVoid': false, 'IsDeleted': false});
      await c.beirut.put('Receipts', 98, {'ReceiptDate': utc(today.subtract(const Duration(days: 100))), 'TotalAmount': 8, 'CurrencyId': 1, 'IsVoid': false, 'IsDeleted': false});
      final (session, shop, _) = await signInAs(c.api);
      final all = AllBranches(session, shop);
      await all.load();

      // Today: by hour, the shop's day (08 to 20) widened to the 22:00 sale.
      var chart = all.salesChart();
      expect(chart.step, ChartStep.hour);
      expect([for (final b in chart.buckets) b.hour], [for (var h = 8; h <= 22; h++) h]);
      var g = chart.groups.single;
      expect([for (final s in g.series) s.name], ['Beirut', 'Jounieh']);
      expect([for (final s in g.series) s.slot], [0, 1], reason: 'the colour follows the branch\'s place in the list');
      expect(g.series[0].values[2], closeTo(12, 1e-9), reason: r'$10 + 179,000 L.L. at 10:00; the voided $5 is left out');
      expect(g.series[1].values[2], 4.5);
      expect(g.series[1].values[14], 3);
      expect(g.best, 2);
      final sales = AllBranches.addUp([for (final b in all.ready) all.sumsOf(b)], (s) => s.sales).single.amount;
      expect(g.totals.fold<double>(0, (a, v) => a + v), closeTo(sales, 1e-9));

      // Last 7 days: one bar a day, yesterday's $50 at Beirut the best.
      all.setPeriod(Period.week);
      await until(() => !all.loading);
      chart = all.salesChart();
      g = chart.groups.single;
      expect(chart.step, ChartStep.day);
      expect(chart.buckets.length, 7);
      expect(chart.buckets.first.from, today.subtract(const Duration(days: 6)));
      expect(g.series[0].values[5], 50);
      expect(g.series[0].values[6], closeTo(12, 1e-9));
      expect(g.series[1].values[6], 7.5);
      expect(g.best, 5);

      // Past 92 days: one bar a week.
      all.setPeriod(Period.picked, from: today.subtract(const Duration(days: 120)), to: today);
      await until(() => !all.loading);
      chart = all.salesChart();
      g = chart.groups.single;
      expect(chart.step, ChartStep.week);
      expect(chart.buckets.length, 18, reason: '121 days in weeks, the last one cut short');
      expect(chart.buckets.last.end, today.add(const Duration(days: 1)));
      expect(g.totals.fold<double>(0, (a, v) => a + v), closeTo(8 + 50 + 12 + 4.5 + 3, 1e-9));
    });

    test('rounds the chart\'s scale up to a step of 1, 2, 2.5 or 5', () {
      expect(niceScale(466.4), (step: 100.0, n: 5));
      expect(niceScale(30.5), (step: 10.0, n: 4));
      expect(niceScale(554.16), (step: 200.0, n: 3));
      expect(niceScale(0), (step: 1.0, n: 4));
    });

    testWidgets('the admin reaches it from the branch chip on Today', (tester) async {
      tester.view.physicalSize = const Size(800, 2200);
      tester.view.devicePixelRatio = 1;
      addTearDown(tester.view.reset);
      final c = (await tester.runAsync(() => twoBranches(keyed: {beirutId})))!;
      final (session, shop, _) = (await tester.runAsync(() => signInAs(c.api)))!;
      final prefs = await SharedPreferences.getInstance();
      await tester.pumpWidget(OwnerApp(
        session: session,
        shop: shop,
        lock: AppLock(prefs: prefs, biometrics: FakeBiometrics(), privacy: FakePrivacy()),
        notify: NotifySettings(prefs: prefs, control: FakeWatchControl(), session: session),
      ));
      await tester.runAsync(() => shop.refresh());
      await tester.pumpAndSettle();

      await tester.tap(find.byKey(const Key('branch-chip')));
      await tester.pumpAndSettle();
      expect(find.text('Jounieh'), findsOneWidget);
      expect(find.text('Needs its recovery code once'), findsOneWidget);

      await tester.tap(find.byKey(const Key('branch-all')));
      await tester.pump();
      await tester.runAsync(() => Future<void>.delayed(const Duration(milliseconds: 500)));
      await tester.pumpAndSettle();

      expect(find.text('Sales, 1 of 2 branches'), findsOneWidget);
      expect(find.text(r'$12'), findsWidgets);
      expect(find.textContaining('Jounieh is not counted'), findsOneWidget);
      expect(find.text('Recovery code needed'), findsOneWidget);
      expect(find.text('Sales by hour'), findsOneWidget);
      expect(find.byType(SalesChartCard), findsOneWidget);
      expect(find.text(r'Busiest hour: 10:00–11:00, $12'), findsOneWidget);
      final semantics = tester.ensureSemantics();
      await tester.tap(find.bySemanticsLabel(r'10:00–11:00: $12'));
      await tester.pumpAndSettle();
      expect(find.text('10:00–11:00'), findsOneWidget);
      expect(find.text('Tap a bar to see each branch.'), findsNothing);
      semantics.dispose();

      await tester.tap(find.text('Cash'));
      await tester.pumpAndSettle();
      expect(find.text('In the drawers now'), findsOneWidget);
      expect(find.text('Closed shifts in this period'), findsOneWidget);
      await tester.tap(find.text('VAT'));
      await tester.pumpAndSettle();
      expect(find.text('VAT on sales (100)'), findsOneWidget);
      expect(find.text('Not filed yet'), findsOneWidget);
      expect(find.text('Amounts before VAT'), findsOneWidget);
      expect(find.text('Taxable sales (100)'), findsOneWidget);
    });
  });
}
