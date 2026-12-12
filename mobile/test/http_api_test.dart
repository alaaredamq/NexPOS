import 'dart:convert';

import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:nexpos_owner/api/owner_api.dart';

import 'login_key_test.dart' show vectorIterations, vectorKey, vectorPassword, vectorProof, vectorSalt, vectorWrapped;

/// The real client against the JSON the cloud sends (shapes pinned by `Cloud.Tests/OwnerEncryptedReadTests.cs`).
void main() {
  late List<http.Request> seen;

  HttpOwnerApi apiAnswering(Object body, {int status = 200}) {
    seen = [];
    return HttpOwnerApi(
      baseUrl: 'https://cloud.test',
      token: 'nxo_abc',
      client: MockClient((request) async {
        seen.add(request);
        return http.Response(jsonEncode(body), status, headers: {'content-type': 'application/json'});
      }),
    );
  }

  test('a page of rows: path, query, bearer token, and the answer\'s shape', () async {
    final api = apiAnswering({
      'asOfUtc': '2026-11-12T09:30:00Z',
      'rows': [
        {'id': 7, 'payload': 'e1.AAAA'},
        {'id': 9, 'payload': 'e1.BBBB'},
      ],
      'nextCursor': '2026-11-12T09:29:59.1234567Z|9',
      'hasMore': true,
    });

    final page = await api.rows('Products', cursor: '2026-11-12T08:00:00.0000000Z|3', limit: 200);

    final request = seen.single;
    expect(request.method, 'GET');
    expect(request.url.path, '/owner/v1/rows');
    expect(request.url.queryParameters, {'table': 'Products', 'limit': '200', 'cursor': '2026-11-12T08:00:00.0000000Z|3'});
    expect(request.headers['Authorization'], 'Bearer nxo_abc');
    expect(page.rows.map((r) => r.id), [7, 9]);
    expect(page.rows.first.payload, 'e1.AAAA');
    expect(page.nextCursor, '2026-11-12T09:29:59.1234567Z|9');
    expect(page.hasMore, isTrue);
    expect(page.asOf, DateTime.utc(2026, 11, 12, 9, 30));
  });

  test('a shop that has never synced has no "as of" time', () async {
    final api = apiAnswering({'asOfUtc': null, 'rows': [], 'nextCursor': null, 'hasMore': false});

    final page = await api.rows('Products');

    expect(page.asOf, isNull);
    expect(page.rows, isEmpty);
    expect(page.nextCursor, isNull);
    expect(seen.single.url.queryParameters.containsKey('cursor'), isFalse, reason: 'no cursor on the first page');
  });

  test('row ids', () async {
    final api = apiAnswering({'asOfUtc': null, 'ids': [1, 2, 5]});

    expect(await api.rowIds('Customers'), [1, 2, 5]);
    expect(seen.single.url.path, '/owner/v1/row-ids');
    expect(seen.single.url.queryParameters, {'table': 'Customers'});
  });

  test('a refusal carries the cloud\'s code and message (lapsed plan)', () async {
    final api = apiAnswering({'code': 'subscription_inactive', 'message': 'The online plan is not active. Contact your provider.'}, status: 402);

    await expectLater(
      api.rows('Products'),
      throwsA(isA<ApiException>().having((e) => e.code, 'code', 'subscription_inactive').having((e) => e.status, 'status', 402)),
    );
  });

  test('an expired sign-in is recognised', () async {
    final api = apiAnswering({'code': 'unauthorized', 'message': 'Please sign in again.'}, status: 401);

    await expectLater(api.rows('Products'), throwsA(isA<ApiException>().having((e) => e.isUnauthorized, 'isUnauthorized', isTrue)));
  });

  test('no signal is reported as offline, not as a crash', () async {
    final api = HttpOwnerApi(baseUrl: 'https://cloud.test', token: 'x', client: MockClient((_) async => throw http.ClientException('no route')));

    await expectLater(api.rows('Products'), throwsA(isA<OfflineException>()));
  });

  group('sign in', () {
    /// A cloud that answers prelogin with [pre] (or a status) and login with [login]; records every request.
    HttpOwnerApi cloud({Map<String, dynamic>? pre, int preStatus = 200, Map<String, dynamic>? login}) {
      seen = [];
      return HttpOwnerApi(
        baseUrl: 'https://cloud.test',
        client: MockClient((request) async {
          seen.add(request);
          if (request.url.path.endsWith('/auth/prelogin')) {
            return http.Response(jsonEncode(pre ?? {'code': 'not_found', 'message': 'no'}), preStatus);
          }
          return http.Response(jsonEncode(login), 200);
        }),
      );
    }

    final loginAnswer = {'token': 'nxo_1', 'displayName': 'Layla', 'clientName': 'Al-Amal Market', 'permissions': 63, 'role': 'owner'};

    test('a login made on the shop PC sends a proof, never the password, and opens the key that comes back', () async {
      final api = cloud(
        pre: {'kdf': 'pbkdf2-sha256', 'salt': vectorSalt, 'iterations': vectorIterations},
        login: {...loginAnswer, 'unlock': 'password', 'wrappedKey': vectorWrapped},
      );

      final result = await api.signIn('layla@shop.test', vectorPassword);

      expect(seen.map((r) => r.url.path), ['/owner/v1/auth/prelogin', '/owner/v1/auth/login']);
      expect(jsonDecode(seen[0].body), {'email': 'layla@shop.test'});
      expect(jsonDecode(seen[1].body), {'email': 'layla@shop.test', 'proof': vectorProof});
      for (final r in seen) {
        expect(r.body, isNot(contains('Correct horse')), reason: 'the password never leaves the phone');
      }
      expect(result.unlocksWithPassword, isTrue);
      expect(result.key!.toBase64(), vectorKey);
    });

    test('a console-made login sends the password and gets no key', () async {
      final api = cloud(pre: {'kdf': 'none', 'salt': null, 'iterations': 0}, login: {...loginAnswer, 'unlock': 'recovery_code', 'wrappedKey': null});

      final result = await api.signIn('layla@shop.test', 'pass-1234');

      expect(jsonDecode(seen[1].body), {'email': 'layla@shop.test', 'password': 'pass-1234'});
      expect(result.unlocksWithPassword, isFalse);
      expect(result.key, isNull);
    });

    test('a cloud without prelogin is signed in to the old way', () async {
      final api = cloud(preStatus: 404, login: loginAnswer);

      final result = await api.signIn('layla@shop.test', 'pass-1234');

      expect(jsonDecode(seen[1].body), {'email': 'layla@shop.test', 'password': 'pass-1234'});
      expect(result.key, isNull);
    });

    test('an older cloud that redirects prelogin to its admin login is signed in to the old way', () async {
      for (final status in [302, 401]) {
        final api = cloud(preStatus: status, login: loginAnswer);

        final result = await api.signIn('layla@shop.test', 'pass-1234');

        expect(jsonDecode(seen[1].body), {'email': 'layla@shop.test', 'password': 'pass-1234'}, reason: 'status $status');
        expect(result.token, 'nxo_1');
      }
    });

    test('an older cloud that answers prelogin with an HTML page is signed in to the old way', () async {
      seen = [];
      final api = HttpOwnerApi(
        baseUrl: 'https://cloud.test',
        client: MockClient((request) async {
          seen.add(request);
          if (request.url.path.endsWith('/auth/prelogin')) return http.Response('<!DOCTYPE html><html></html>', 200);
          return http.Response(jsonEncode(loginAnswer), 200);
        }),
      );

      final result = await api.signIn('layla@shop.test', 'pass-1234');

      expect(jsonDecode(seen[1].body), {'email': 'layla@shop.test', 'password': 'pass-1234'});
      expect(result.token, 'nxo_1');
    });

    test('a cloud asking for too few rounds gets nothing', () async {
      final api = cloud(pre: {'kdf': 'pbkdf2-sha256', 'salt': vectorSalt, 'iterations': 1000}, login: loginAnswer);

      await expectLater(api.signIn('layla@shop.test', vectorPassword), throwsA(isA<ApiException>()));
      expect(seen, hasLength(1), reason: 'no login request, so not even a weak proof was sent');
    });

    test('a key that does not open falls back to the recovery code instead of failing the sign-in', () async {
      final api = cloud(
        pre: {'kdf': 'pbkdf2-sha256', 'salt': vectorSalt, 'iterations': vectorIterations},
        login: {...loginAnswer, 'unlock': 'password', 'wrappedKey': 'e1.${'A' * 80}'},
      );

      final result = await api.signIn('layla@shop.test', vectorPassword);

      expect(result.key, isNull);
      expect(result.token, 'nxo_1');
    });
  });
}
