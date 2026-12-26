import 'dart:convert';
import 'dart:typed_data';

import 'package:coduo_admin/state/session.dart';
import 'package:coduo_admin/util/files.dart';
import 'package:coduo_admin/widgets/console.dart' show Glass;
import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;

import 'support/drive.dart';
import 'support/fake_cloud.dart';

http.Response reply(Object? body, [int status = 200]) =>
    http.Response.bytes(utf8.encode(jsonEncode(body)), status, headers: {'content-type': 'application/json; charset=utf-8'});

/// Demo requests, what "needs you" leads to, and the online menus with their Excel import.
void main() {
  late FakeCloud cloud;
  late Session session;

  setUp(() {
    cloud = FakeCloud();
    session = Session(store: MemoryTokenStore(), client: cloud.client);
  });

  Future<void> open(WidgetTester tester) async {
    await startApp(tester, session);
    await signIn(tester);
  }

  testWidgets('demo requests: on Home, then a page that clears the badge, and a client made from one', (tester) async {
    cloud.overrides['GET /demo-requests'] = (_) => reply(fixture('demos'));
    await open(tester);
    expect(find.text('3 shops asked for a demo'), findsOneWidget);
    expect(find.text('3 new'), findsOneWidget);
    expect(session.demos.unseen, 3);

    await press(tester, find.text('3 shops asked for a demo'));
    expect(find.text('Mini market in Saida, two cash desks'), findsOneWidget);
    expect(find.text('مطعم فلافل في طرابلس'), findsOneWidget);
    expect(cloud.sent('POST', '/demo-requests/seen'), hasLength(1));
    expect(session.demos.unseen, 0);

    await tester.scrollUntilVisible(find.text('Mini market in Saida, two cash desks'), 200, scrollable: page);
    await press(tester, find.descendant(of: find.ancestor(of: find.text('Mini market in Saida, two cash desks'), matching: find.byType(Glass)), matching: find.text('Done')));
    expect(jsonDecode(cloud.sent('PUT', '/demo-requests/1').single.body), {'done': true});

    // The newest one becomes a client: its number and what it asked for are filled in.
    await tester.tap(find.byTooltip('More').first);
    await tester.pumpAndSettle();
    await tester.tap(find.text('Make them a client'));
    await tester.pumpAndSettle();
    expect(find.text('+961 71 333 444'), findsOneWidget);
    expect(find.textContaining('Clothes shop, Jounieh, Basic, Rita'), findsOneWidget);
    await tester.enterText(find.widgetWithText(TextField, 'Shop name'), 'Rita Fashion');
    await tester.tap(find.text('Online menu only'));
    await tester.pumpAndSettle();
    await doneTyping(tester);
    await toastGone(tester);
    await tester.scrollUntilVisible(find.text('Create client'), 200, scrollable: page);
    await press(tester, find.text('Create client'));
    final body = jsonDecode(cloud.sent('POST', '/clients').single.body) as Map;
    expect(body['phone'], '+961 71 333 444');
    expect(jsonDecode(cloud.sent('PUT', '/demo-requests/3').single.body), {'done': true});
    expect(find.text('What they bought'), findsOneWidget); // on the new client's page
  });

  testWidgets('a demo request that comes in while the app is open is announced', (tester) async {
    await open(tester);
    cloud.overrides['GET /demo-requests'] = (_) => reply(fixture('demos'));
    await tester.pump(const Duration(seconds: 61));
    await tester.pumpAndSettle();
    expect(find.text('3 new demo requests'), findsOneWidget);
    await tester.tap(find.text('Open'));
    await tester.pumpAndSettle();
    expect(find.text('Demo requests'), findsOneWidget);
  });

  testWidgets('each thing that needs you opens the page that settles it', (tester) async {
    cloud.overrides['GET /overview'] = (_) => reply(fixture('overview_busy'));
    await open(tester);
    await press(tester, find.text('Offline Grocer'));
    expect(find.text('Renew a key'), findsOneWidget);
    expect(cloud.sent('GET', '/licenses/2'), hasLength(1));
    await tester.pageBack();
    await tester.pumpAndSettle();
    await press(tester, find.text('1 licence not linked to a client'));
    expect(cloud.sent('GET', '/licenses').last.url.queryParameters['show'], 'unassigned');
    await tester.pageBack();
    await tester.pumpAndSettle();
    await press(tester, find.text('Juice Corner'));
    expect(find.text('What they bought'), findsOneWidget);
  });

  testWidgets('the back button returns to Home before it leaves the app', (tester) async {
    await open(tester);
    await tester.tap(find.text('More').last);
    await tester.pumpAndSettle();
    expect(find.text('Online menus'), findsOneWidget);
    await tester.binding.handlePopRoute();
    await tester.pumpAndSettle();
    expect(find.text('Collected this month'), findsOneWidget);
  });

  testWidgets('online menus: the list, its filters and one menu', (tester) async {
    await open(tester);
    await tester.tap(find.text('More').last);
    await tester.pumpAndSettle();
    await press(tester, find.text('Online menus'));
    expect(find.text('Cedar Bakery'), findsOneWidget);
    await press(tester, chip('Not published'));
    expect(find.text('Cedar Bakery'), findsNothing);
    expect(find.text('3 items · 2 sections · 3 without a picture'), findsOneWidget);
    await press(tester, find.text('Juice Corner'));
    expect(find.text('/m/juice-corner'), findsOneWidget);
    for (final line in ['See the menu', 'Edit the menu', 'Import items from Excel', 'Open the client']) {
      expect(find.text(line), findsOneWidget, reason: line);
    }
    expect(find.textContaining('Copy'), findsNothing);
  });

  group('importing a menu from Excel', () {
    final pick = Files.pick, save = Files.save;
    tearDown(() {
      Files.pick = pick;
      Files.save = save;
    });

    Future<void> openImport(WidgetTester tester) async {
      await open(tester);
      await tester.tap(find.text('Clients').last);
      await tester.pumpAndSettle();
      await press(tester, find.text('Cedar Bakery'));
      await press(tester, find.text('Online menu'));
      await press(tester, find.text('Import items from Excel'));
    }

    testWidgets('another kind of file is refused without sending it', (tester) async {
      Files.pick = (_) async => PickedFile('menu.xls', Uint8List(4));
      await openImport(tester);
      await press(tester, find.text('Choose the file'));
      expect(find.textContaining('Choose an Excel workbook (.xlsx)'), findsOneWidget);
      expect(cloud.requests.where((r) => r.url.path.contains('/menu/import')), isEmpty);
    });

    testWidgets('the template is saved on the phone', (tester) async {
      (String, int)? saved;
      Files.save = (name, bytes, _) async {
        saved = (name, bytes.length);
        return true;
      };
      cloud.overrides['GET /clients/1/menu/template'] = (_) =>
          http.Response.bytes(const [80, 75, 3, 4], 200, headers: {'content-disposition': "attachment; filename=menu.xlsx; filename*=UTF-8''cedar-menu.xlsx"});
      await openImport(tester);
      await press(tester, find.text('Save the template'));
      expect(saved, ('cedar-menu.xlsx', 4));
    });

    testWidgets('every item is reviewed, a problem is corrected, and only a confirmed list is added', (tester) async {
      Files.pick = (_) async => PickedFile('menu.xlsx', Uint8List.fromList(const [80, 75, 3, 4]));
      await openImport(tester);
      await press(tester, find.text('Choose the file'));
      expect(cloud.sent('POST', '/clients/1/menu/import').single.bodyBytes, [80, 75, 3, 4]);
      for (final text in ['Orange juice', 'Avocado cocktail', 'عصير رمان', 'No section', 'new section', 'Add 3 items']) {
        await tester.scrollUntilVisible(find.text(text).first, 120, scrollable: page);
        expect(find.text(text), findsWidgets, reason: text);
      }

      await press(tester, chip('Problems'));
      expect(find.text('Orange juice'), findsNothing);
      await press(tester, find.text('Lemonade'));
      expect(find.text('Price "three" is not a number.'), findsOneWidget);
      await tester.enterText(find.widgetWithText(TextField, 'Price'), '3');
      await press(tester, find.text('Save'));
      final check = cloud.sent('POST', '/clients/1/menu/import/rows').single;
      expect(check.url.queryParameters.containsKey('apply'), isFalse);
      final rows = (jsonDecode(check.body) as Map)['rows'] as List;
      expect(rows, hasLength(4));
      expect(rows[1], containsPair('price', '3'));
      expect(rows[1], containsPair('hidden', '')); // untouched switches stay as the file has them

      // Nothing is added until it is confirmed.
      await press(tester, find.text('Add 3 items'));
      expect(find.text("Add to Cedar Bakery's menu?"), findsOneWidget);
      expect(cloud.sent('POST', '/clients/1/menu/import/rows'), hasLength(1));
      await press(tester, find.widgetWithText(FilledButton, 'Add 3 items').last);
      expect(cloud.sent('POST', '/clients/1/menu/import/rows').last.url.queryParameters['apply'], 'true');
      expect(find.text('ON THE MENU NOW'), findsOneWidget);
      await press(tester, find.text('Done'));
      expect(find.text('Import items from Excel'), findsOneWidget);
    });

    testWidgets('going back from a reviewed list asks first', (tester) async {
      Files.pick = (_) async => PickedFile('menu.xlsx', Uint8List.fromList(const [80, 75, 3, 4]));
      await openImport(tester);
      await press(tester, find.text('Choose the file'));
      await tester.binding.handlePopRoute();
      await tester.pumpAndSettle();
      expect(find.text('Leave the import?'), findsOneWidget);
      await press(tester, find.text('Cancel'));
      expect(find.text('Review before adding'), findsOneWidget);
    });
  });
}
