import 'dart:convert';

import 'package:cryptography/cryptography.dart';

import 'shop_key.dart';

/// How a login's password turns into what is sent to the cloud and into the key that opens the shop key. Must match the shop PC
/// exactly (`Sync/LoginKey.cs`); `test/login_key_test.dart` checks a vector the C# code made.
///
/// PBKDF2-SHA256 stretches the password with the login's salt. HMAC-SHA256 of the result with `coduo-login-proof` is the **proof**
/// (sent at sign-in instead of the password); with `coduo-login-wrap` it is the **wrapping key** that opens the locked shop key the
/// cloud hands back. The password never leaves the phone, and the proof cannot be turned into the wrapping key.
class LoginKey {
  const LoginKey._(this.proof, this._wrap);

  static const kdf = 'pbkdf2-sha256';

  /// Fewer rounds than the shop PC would ever use: a cloud asking for this little is refused rather than trusted.
  static const minIterations = 100000;
  static const maxIterations = 5000000;

  /// Base64, as the cloud expects it.
  final String proof;
  final List<int> _wrap;

  /// Stretches [password]. On Android this runs in native code; elsewhere in Dart off the main isolate. Takes about a second on
  /// purpose: that is what makes guessing slow.
  static Future<LoginKey> derive(String password, String saltBase64, int iterations) async {
    if (iterations < minIterations || iterations > maxIterations) {
      throw ArgumentError.value(iterations, 'iterations', 'out of range');
    }
    final master = await Pbkdf2(macAlgorithm: Hmac.sha256(), iterations: iterations, bits: 256)
        .deriveKeyFromPassword(password: password, nonce: base64.decode(saltBase64));
    final hmac = Hmac.sha256();
    final proof = await hmac.calculateMac(utf8.encode('coduo-login-proof'), secretKey: master);
    final wrap = await hmac.calculateMac(utf8.encode('coduo-login-wrap'), secretKey: master);
    return LoginKey._(base64.encode(proof.bytes), wrap.bytes);
  }

  /// Opens the locked shop key from the cloud. Throws [RowDecryptException] when it does not open (another password, or altered).
  Future<ShopKey> unwrap(String wrappedKey) async {
    final opener = ShopKey.fromBase64(base64.encode(_wrap));
    final bytes = await opener.open('login-key', 'shop', wrappedKey);
    return ShopKey.fromBase64(base64.encode(bytes));
  }
}
