import 'dart:convert';

import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:nexpos_owner/api/owner_api.dart';
import 'package:nexpos_owner/crypto/login_key.dart';
import 'package:nexpos_owner/crypto/shop_key.dart';
import 'package:nexpos_owner/data/all_branches.dart';
import 'package:nexpos_owner/data/shop_data.dart';
import 'package:nexpos_owner/main.dart';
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
  await beirut.put('Expenses', 1, {'ExpenseDate': day(today), 'Amount': 4, 'CurrencyId': 1, 'Status': 0, 'IsDeleted': false});
  await beirut.put('Expenses', 2, {'ExpenseDate': day(today), 'Amount': 100, 'CurrencyId': 1, 'Status': 1, 'IsDeleted': false});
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
    });
  });
}
