import 'dart:convert';

import 'package:flutter_test/flutter_test.dart';
import 'package:nexpos_owner/crypto/login_key.dart';
import 'package:nexpos_owner/crypto/shop_key.dart';

/// Made by the shop PC's own C# code (`Sync/LoginKey.cs`); the same numbers are in `Cloud.Tests/PasswordUnlockTests.cs`, so the
/// phone and the till cannot drift apart on the format without a test failing. The password has a non-ASCII character on purpose.
const vectorPassword = 'Correct horse 42 ☕';
const vectorKey = 'bA1VKe36A3wB6xWiU8Y5ys+stOfkp0ibrS9LYyYT3eQ=';
const vectorSalt = 'J2O79RBLqeC+o4VgZkzE4Q==';
const vectorIterations = 100000;
const vectorProof = 'YgtGFNXUrzBuKQaTBFtmKmnXb2R77yTH3S7hpLBxj68=';
const vectorWrapped = 'e1.uy3277J+V8th3RPyDA0v7Rq+jLrmgD7hxy1hiZapmLVxB15w6IhngPnGIzKjyrgXBRQoDlYokZcIpV2N';

void main() {
  test('the phone makes the same proof as the shop PC and opens the key it locked', () async {
    final derived = await LoginKey.derive(vectorPassword, vectorSalt, vectorIterations);
    expect(derived.proof, vectorProof);
    expect((await derived.unwrap(vectorWrapped)).toBase64(), vectorKey);
  });

  test('another password neither matches the proof nor opens the key', () async {
    final derived = await LoginKey.derive('Correct horse 43 ☕', vectorSalt, vectorIterations);
    expect(derived.proof, isNot(vectorProof));
    expect(() => derived.unwrap(vectorWrapped), throwsA(isA<RowDecryptException>()));
  });

  test('the proof the cloud sees does not open the key', () async {
    final asKey = ShopKey.fromBase64(vectorProof);
    expect(() => asKey.open('login-key', 'shop', vectorWrapped), throwsA(isA<RowDecryptException>()));
  });

  test('too few or too many rounds are refused before any work', () {
    expect(() => LoginKey.derive('x', vectorSalt, 1000), throwsArgumentError);
    expect(() => LoginKey.derive('x', vectorSalt, 10000000), throwsArgumentError);
    expect(base64.decode(vectorSalt), hasLength(16));
  });
}
