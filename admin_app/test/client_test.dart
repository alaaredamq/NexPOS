import 'dart:convert';
import 'dart:typed_data';

import 'package:coduo_admin/api/admin_api.dart' show isoDay;
import 'package:coduo_admin/api/models.dart';
import 'package:coduo_admin/screens/licence_screens.dart' show isFurtherBranch;
import 'package:coduo_admin/state/session.dart';
import 'package:coduo_admin/util/files.dart';
import 'package:coduo_admin/util/format.dart';
import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;

import 'support/drive.dart';
import 'support/fake_cloud.dart';

http.Response reply(Object? body, [int status = 200]) =>
    http.Response.bytes(utf8.encode(jsonEncode(body)), status, headers: {'content-type': 'application/json; charset=utf-8'});

/// A client's own pages: branches, phone logins, licence keys, and what they bought.
void main() {
  late FakeCloud cloud;
  late Session session;

  setUp(() {
    cloud = FakeCloud();
    session = Session(store: MemoryTokenStore(), client: cloud.client);
  });

  Future<void> openClient(WidgetTester tester) async {
    await startApp(tester, session);
    await signIn(tester);
    await tester.tap(find.text('Clients').last);
    await tester.pumpAndSettle();
    await press(tester, find.text('Cedar Bakery'));
  }

  testWidgets('a branch added shows its connection link once, then the branch', (tester) async {
    await openClient(tester);
    await press(tester, find.text('Branches'));
    await press(tester, find.text('Add a branch'));
    expect(find.textContaining('A further branch costs less'), findsOneWidget);
    await tester.enterText(find.widgetWithText(TextField, 'Name'), 'Achrafieh');
    await tester.pumpAndSettle();
    await press(tester, find.text('Add branch'));
    expect((jsonDecode(cloud.sent('POST', '/clients/1/sites').single.body) as Map)['name'], 'Achrafieh');
    expect(find.text('http://localhost:5290/enroll/9CGV-NW9R-D9KQ'), findsOneWidget);
    await tester.binding.handlePopRoute();
    await tester.pumpAndSettle();
    expect(cloud.requests.last.url.path, contains('/sites/'));
  });

  testWidgets('with several branches, a login needs one picked, or admin', (tester) async {
    cloud.overrides['GET /clients/1'] = (_) => reply(fixture('client_branches'));
    await openClient(tester);
    await press(tester, find.text('Phone logins'));
    expect(find.textContaining('Hamra'), findsOneWidget);
    expect(find.textContaining('Admin: every branch'), findsOneWidget);

    await press(tester, find.text('Add a login'));
    await tester.enterText(find.byType(TextField).first, 'sami@example.com');
    await doneTyping(tester);
    await tester.scrollUntilVisible(find.text('Add phone login'), 200, scrollable: page);
    await press(tester, find.text('Add phone login'));
    expect(find.text('Pick which branch they see.'), findsOneWidget);
    expect(cloud.sent('POST', '/clients/1/logins'), isEmpty);

    await press(tester, find.text('Achrafieh only'));
    await tester.scrollUntilVisible(find.text('Add phone login'), 200, scrollable: page);
    await press(tester, find.text('Add phone login'));
    final body = jsonDecode(cloud.sent('POST', '/clients/1/logins').single.body) as Map;
    expect(body['siteId'], 'e51c49bd-a197-46cd-9e0c-07108cd73c36');
    expect(body['isAdmin'], isNot(true));
  });

  testWidgets('a login becomes an admin only after asking', (tester) async {
    cloud.overrides['GET /clients/1'] = (_) => reply(fixture('client_branches'));
    await openClient(tester);
    await press(tester, find.text('Phone logins'));
    await press(tester, find.text('hamra@example.com'));
    await press(tester, find.text('Change which branch they see'));
    await press(tester, find.text('Admin: every branch').last);
    expect(find.textContaining('Do this only when the owner asks'), findsOneWidget);
    await press(tester, find.text('Make admin'));
    expect((jsonDecode(cloud.sent('PUT', '/clients/1/logins/1').single.body) as Map)['isAdmin'], true);
  });

  testWidgets('renewing a key early keeps the days left, and "Paid in full" fills the price', (tester) async {
    final today = dayOf(DateTime.now());
    final old = today.add(const Duration(days: 20));
    final licence = {...(fixture('licenses') as List).first as Map, 'validUntil': isoDay(old)};
    cloud.overrides['GET /licenses/1'] = (_) => reply(licence);
    cloud.overrides['GET /clients/1/licenses'] = (_) => reply([licence]);
    cloud.overrides['POST /licenses/issue'] = (_) => reply(fixture('license_issue'), 201);
    await openClient(tester);
    await press(tester, find.text('Licences'));
    await press(tester, find.textContaining('ABCDE-I2345').first);
    await tester.scrollUntilVisible(find.text('Renew'), 200, scrollable: page);
    await press(tester, find.text('Renew'));

    final until = DateTime(old.year, old.month, old.day + 365);
    await tester.scrollUntilVisible(find.text(formatDay(until)), 200, scrollable: page);
    // Pro, first branch, one extra PC.
    await tester.scrollUntilVisible(find.text('Paid in full'), 200, scrollable: page);
    expect(find.text(r'$260 a year'), findsOneWidget);
    await press(tester, find.text('Paid in full'));
    await tester.scrollUntilVisible(find.widgetWithText(TextField, 'Signing key passphrase'), 200, scrollable: page);
    await tester.enterText(find.widgetWithText(TextField, 'Signing key passphrase'), 'test-passphrase');
    await doneTyping(tester);
    await tester.scrollUntilVisible(find.text('Issue the key'), 200, scrollable: page);
    await press(tester, find.text('Issue the key'));

    final body = jsonDecode(cloud.sent('POST', '/licenses/issue').single.body) as Map;
    expect(body['until'], isoDay(until));
    expect(body['plan'], 'pro');
    expect(body['seats'], 2);
    expect(body['paymentAmount'], 260);
    expect(find.textContaining('Key ready: send it to Cedar Bakery'), findsOneWidget);
  });

  test('a further branch is told from the first by which PC got its key first', () {
    Licence key(int id, String pc, {String status = 'Updates', String kind = 'Full'}) =>
        Licence.fromJson({...(fixture('licenses') as List).first as Map<String, dynamic>, 'id': id, 'machineId': pc, 'status': status, 'kind': kind});
    expect(isFurtherBranch([], 'A'), isFalse);
    expect(isFurtherBranch([key(1, 'A')], 'A'), isFalse); // a renewal
    expect(isFurtherBranch([key(1, 'A')], 'b'), isTrue);
    expect(isFurtherBranch([key(1, 'A'), key(2, 'B')], 'A'), isFalse); // the first branch stays the first
    expect(isFurtherBranch([key(1, 'A', status: 'Expired')], 'B'), isFalse);
    expect(isFurtherBranch([key(1, 'A', kind: 'Trial')], 'B'), isFalse);
  });

  testWidgets('Finance is saved as a CSV file for the period on screen', (tester) async {
    final save = Files.save;
    addTearDown(() => Files.save = save);
    (String, String)? saved;
    Files.save = (String name, Uint8List bytes, String mime) async {
      saved = (name, utf8.decode(bytes));
      return true;
    };
    cloud.overrides['GET /finance/export'] = (_) => http.Response('Date,Who', 200, headers: {'content-disposition': 'attachment; filename=finance-2026-11.csv'});
    await startApp(tester, session);
    await signIn(tester);
    await tester.tap(find.text('Finance').last);
    await tester.pumpAndSettle();
    await press(tester, find.byTooltip('Save as CSV'));
    expect(saved, ('finance-2026-11.csv', 'Date,Who'));
    expect(cloud.sent('GET', '/finance/export').single.url.queryParameters, {'m': ((fixture('summary') as Map)['period'] as Map)['query'].toString().split('=').last});
  });

  test('phone numbers as WhatsApp wants them', () {
    expect(whatsAppNumber('03 123 456'), '9613123456');
    expect(whatsAppNumber('70-555 111'), '96170555111');
    expect(whatsAppNumber('+961 71 333 444'), '96171333444');
    expect(whatsAppNumber('00961 3 123 456'), '9613123456');
    expect(whatsAppNumber('961 3 123 456'), '9613123456');
    expect(whatsAppNumber('no phone'), isNull);
    expect(whatsAppLink('76 111 222', text: 'Hello, you'), 'https://wa.me/96176111222?text=Hello%2C%20you');
  });
}
