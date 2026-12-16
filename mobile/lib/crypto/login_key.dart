import 'dart:convert';
import 'dart:math';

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

  /// What the shop PC uses for a new login, and so what the phone uses when it locks the key itself.
  static const defaultIterations = 600000;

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

  /// Locks [key] with [password] under a new random salt, as the shop PC does (`LoginKey.Lock`): what the cloud stores so that the
  /// password alone opens the key from then on. Used once, after a console-made login opened the data with the recovery code.
  static Future<LockedLogin> lock(ShopKey key, String password, {int iterations = defaultIterations}) async {
    final random = Random.secure();
    final salt = base64.encode(List<int>.generate(16, (_) => random.nextInt(256)));
    final derived = await derive(password, salt, iterations);
    return LockedLogin(salt: salt, iterations: iterations, proof: derived.proof, wrappedKey: await derived.lockKey(key), login: derived);
  }

  /// Locks [key] with this password, as the cloud keeps it: how an admin leaves the key of each branch it adds.
  Future<String> lockKey(ShopKey key) =>
      ShopKey.fromBase64(base64.encode(_wrap)).seal('login-key', 'shop', base64.decode(key.toBase64()));

  /// Opens the locked shop key from the cloud. Throws [RowDecryptException] when it does not open (another password, or altered).
  Future<ShopKey> unwrap(String wrappedKey) async {
    final opener = ShopKey.fromBase64(base64.encode(_wrap));
    final bytes = await opener.open('login-key', 'shop', wrappedKey);
    return ShopKey.fromBase64(base64.encode(bytes));
  }
}

/// A shop key locked with a login's password, in the form the cloud stores (`POST /owner/v1/auth/password-unlock`).
class LockedLogin {
  const LockedLogin({required this.salt, required this.iterations, required this.proof, required this.wrappedKey, this.login});

  final String salt;
  final int iterations;
  final String proof;
  final String wrappedKey;

  /// The password it was locked with, stretched: kept in memory by an admin to lock the next branch's key the same way.
  final LoginKey? login;
}
