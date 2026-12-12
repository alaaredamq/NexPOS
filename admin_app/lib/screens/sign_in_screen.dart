import 'package:flutter/foundation.dart';
import 'package:flutter/material.dart';
import 'package:provider/provider.dart';

import '../api/admin_api.dart';
import '../config.dart';
import '../state/session.dart';
import '../theme.dart';
import '../widgets/common.dart';
import '../widgets/console.dart';
import '../widgets/fx.dart';
import '../widgets/theme_switch.dart';

/// The provider's sign-in: the same username and password as the console at /console. It opens like the console: the cloud draws
/// itself, its eyes pop open, the word fades in, and the glass form rises into place. The eyes close while you type the password.
class SignInScreen extends StatefulWidget {
  const SignInScreen({super.key});

  @override
  State<SignInScreen> createState() => _SignInScreenState();
}

class _SignInScreenState extends State<SignInScreen> with SingleTickerProviderStateMixin {
  final _user = TextEditingController();
  final _password = TextEditingController();
  final _passwordFocus = FocusNode();
  late final _cloud = TextEditingController(text: context.read<Session>().cloudUrl);
  late final AnimationController _intro = AnimationController(vsync: this, duration: const Duration(milliseconds: 2300));
  bool _busy = false;
  bool _showPassword = false;
  String? _error;

  @override
  void initState() {
    super.initState();
    _passwordFocus.addListener(() => setState(() {}));
  }

  @override
  void didChangeDependencies() {
    super.didChangeDependencies();
    if (_intro.isDismissed) {
      if (motionOn(context)) {
        _intro.forward();
      } else {
        _intro.value = 1;
      }
    }
  }

  @override
  void dispose() {
    _user.dispose();
    _password.dispose();
    _passwordFocus.dispose();
    _cloud.dispose();
    _intro.dispose();
    super.dispose();
  }

  String get _deviceName => switch (defaultTargetPlatform) {
    TargetPlatform.android => 'Admin app (Android)',
    TargetPlatform.iOS => 'Admin app (iPhone)',
    _ => 'Admin app',
  };

  Future<void> _signIn() async {
    if (_user.text.trim().isEmpty || _password.text.isEmpty) {
      setState(() => _error = 'Enter your username and password.');
      return;
    }
    setState(() {
      _busy = true;
      _error = null;
    });
    try {
      await context.read<Session>().signIn(_user.text, _password.text, deviceName: _deviceName, cloud: _cloud.text);
    } on ApiException catch (e) {
      setState(() => _error = e.message);
    } on OfflineException catch (e) {
      setState(() => _error = '$e');
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  double _phase(double from, double to, [Curve curve = Tokens.ease]) => curve.transform(((_intro.value - from) / (to - from)).clamp(0.0, 1.0));

  @override
  Widget build(BuildContext context) {
    final reason = context.watch<Session>().signedOutReason;
    final shut = _passwordFocus.hasFocus && !_showPassword;
    return Scaffold(
      body: SafeArea(
        child: Stack(
          children: [
            Center(
              child: SingleChildScrollView(
                padding: const EdgeInsets.all(24),
                child: ConstrainedBox(
                  constraints: const BoxConstraints(maxWidth: 420),
                  child: AnimatedBuilder(
                    animation: _intro,
                    builder: (context, form) {
                      final word = _phase(.45, .72);
                      final rise = _phase(.58, 1);
                      return Column(
                        crossAxisAlignment: CrossAxisAlignment.stretch,
                        children: [
                          Center(
                            child: CloudMark(size: 128, shut: shut, draw: _phase(.04, .5, Curves.easeInOutCubic), open: _phase(.38, .56, Curves.easeOutBack)),
                          ),
                          Opacity(
                            opacity: word,
                            child: Transform.translate(offset: Offset(0, 10 * (1 - word)), child: const _SignWord()),
                          ),
                          const SizedBox(height: 26),
                          Opacity(
                            opacity: rise,
                            child: Transform.translate(
                              offset: Offset(0, 40 * (1 - rise)),
                              child: Transform.scale(scale: .97 + .03 * rise, child: form),
                            ),
                          ),
                        ],
                      );
                    },
                    child: _form(reason),
                  ),
                ),
              ),
            ),
            // Light or dark, top right (the console's floating toggle).
            const Positioned(top: 10, right: 14, child: ThemeToggle()),
          ],
        ),
      ),
    );
  }

  Widget _form(String? reason) {
    return Glass(
      radius: 24,
      glow: Tokens.navy,
      padding: const EdgeInsets.fromLTRB(22, 22, 22, 12),
      child: AutofillGroup(
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            GradientText('Sign in', style: const TextStyle(fontSize: 26, fontWeight: FontWeight.w600, letterSpacing: -.8)),
            const SizedBox(height: 6),
            const MutedText('Provider console. The same username and password as the console in the browser.'),
            if (reason != null) ...[const SizedBox(height: 12), _Notice(reason, tone: Tokens.warn, toneBg: Tokens.warnBg)],
            const SizedBox(height: 20),
            TextField(
              controller: _user,
              decoration: const InputDecoration(labelText: 'Username', prefixIcon: Icon(Icons.person_outline)),
              autofillHints: const [AutofillHints.username],
              autocorrect: false,
              textInputAction: TextInputAction.next,
            ),
            const SizedBox(height: 14),
            TextField(
              controller: _password,
              focusNode: _passwordFocus,
              obscureText: !_showPassword,
              decoration: InputDecoration(
                labelText: 'Password',
                prefixIcon: const Icon(Icons.lock_outline),
                suffixIcon: IconButton(
                  tooltip: _showPassword ? 'Hide password' : 'Show password',
                  icon: Icon(_showPassword ? Icons.visibility_off : Icons.visibility),
                  onPressed: () => setState(() => _showPassword = !_showPassword),
                ),
              ),
              autofillHints: const [AutofillHints.password],
              onSubmitted: (_) => _signIn(),
            ),
            AnimatedSize(
              duration: const Duration(milliseconds: 260),
              curve: Tokens.ease,
              child: _error == null ? const SizedBox(width: double.infinity) : Padding(padding: const EdgeInsets.only(top: 14), child: _Notice(_error!)),
            ),
            const SizedBox(height: 20),
            FilledButton(
              onPressed: _busy ? null : _signIn,
              child: _busy
                  ? SizedBox(width: 22, height: 22, child: CircularProgressIndicator(strokeWidth: 2.5, color: Tokens.onGrad))
                  : const Row(mainAxisSize: MainAxisSize.min, children: [Text('Sign in'), SizedBox(width: 8), Icon(Icons.arrow_forward, size: 18)]),
            ),
            const SizedBox(height: 6),
            Theme(
              data: Theme.of(context).copyWith(dividerColor: Colors.transparent),
              child: ExpansionTile(
                tilePadding: EdgeInsets.zero,
                title: Text('CLOUD ADDRESS', style: monoCaps(size: 11, color: Tokens.muted)),
                children: [
                  TextField(
                    controller: _cloud,
                    keyboardType: TextInputType.url,
                    autocorrect: false,
                    decoration: const InputDecoration(helperText: 'Only to sign in to a test cloud. Normally leave it.'),
                  ),
                  Align(
                    alignment: AlignmentDirectional.centerEnd,
                    child: TextButton(onPressed: () => _cloud.text = defaultCloudUrl, child: const Text('Use the live cloud')),
                  ),
                ],
              ),
            ),
          ],
        ),
      ),
    );
  }
}

/// "CODUO" over "— CLOUD —", spaced wide, as on the console's sign-in.
class _SignWord extends StatelessWidget {
  const _SignWord();

  @override
  Widget build(BuildContext context) {
    Widget rule() => Container(
      width: 26,
      height: 2,
      decoration: BoxDecoration(color: Tokens.accent, borderRadius: BorderRadius.circular(2)),
    );
    return Column(
      children: [
        const SizedBox(height: 6),
        Padding(
          padding: EdgeInsetsDirectional.only(start: 7.7),
          child: Text(
            'CODUO',
            style: TextStyle(fontSize: 24, fontWeight: FontWeight.w600, letterSpacing: 7.7, color: Tokens.hi, height: 1),
          ),
        ),
        const SizedBox(height: 10),
        Row(
          mainAxisAlignment: MainAxisAlignment.center,
          children: [
            rule(),
            const SizedBox(width: 10),
            Padding(
              padding: const EdgeInsetsDirectional.only(start: 5.5),
              child: Text(
                'CLOUD',
                style: monoCaps(size: 11, color: Tokens.accent, spacing: 5.5).copyWith(shadows: [Shadow(color: Tokens.accent.withAlpha(0x99), blurRadius: 12)]),
              ),
            ),
            const SizedBox(width: 10),
            rule(),
          ],
        ),
      ],
    );
  }
}

/// The console's `.error` box (or a warning, with [color]).
class _Notice extends StatelessWidget {
  const _Notice(this.text, {this.tone, this.toneBg});
  final String text;
  final Color? tone;
  final Color? toneBg;
  Color get color => tone ?? Tokens.bad;
  Color get bg => toneBg ?? Tokens.badBg;

  @override
  Widget build(BuildContext context) {
    return Container(
      padding: const EdgeInsets.symmetric(horizontal: 14, vertical: 10),
      decoration: BoxDecoration(
        color: bg,
        borderRadius: BorderRadius.circular(12),
        border: Border.all(color: color.withValues(alpha: .35)),
        boxShadow: [BoxShadow(color: color.withValues(alpha: .3), blurRadius: 30, spreadRadius: -12)],
      ),
      child: Text(
        text,
        style: TextStyle(color: Color.lerp(color, Tokens.hi, Tokens.isLight ? .35 : .55), fontWeight: FontWeight.w500),
      ),
    );
  }
}
