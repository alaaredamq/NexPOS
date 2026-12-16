import 'dart:async';

import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:provider/provider.dart';

import '../api/owner_api.dart';
import '../data/shop_data.dart';
import '../l10n.dart';
import '../state/session.dart';
import '../theme.dart';
import '../widgets/common.dart';
import '../widgets/motion.dart';

/// Opens the shop's data on this phone. A login made on the shop PC types its password (the cloud hands back the shop key locked with
/// it); any other login, or an owner who prefers it, types the recovery code.
///
/// Asks for the shop's recovery code once. The phone keeps the key (secure storage) and checks it against the shop's real data
/// before accepting it, so a code from another shop or an old one is refused instead of showing an empty app.
class UnlockScreen extends StatefulWidget {
  const UnlockScreen({super.key});

  @override
  State<UnlockScreen> createState() => _UnlockScreenState();
}

class _UnlockScreenState extends State<UnlockScreen> {
  final _code = TextEditingController();
  final _password = TextEditingController();
  bool _busy = false;
  bool _showPassword = false;

  /// Password for a login made on the shop PC; the recovery code otherwise, or when the owner asks for it. An admin whose phone already
  /// holds other branches' keys is opening a branch it has not added yet: that takes the branch's recovery code, once.
  late bool _withPassword =
      context.read<Session>().unlocksWithPassword && !(context.read<Session>().isAdmin && context.read<ShopData>().hasAnyBranchKey);

  /// The branch being opened, for an admin with more than one.
  String? get _branchName {
    final session = context.read<Session>();
    return session.multiBranch ? session.branch?.name : null;
  }
  String? _problem;

  @override
  void dispose() {
    _code.dispose();
    _password.dispose();
    super.dispose();
  }

  Future<void> _paste() async {
    final clip = await Clipboard.getData(Clipboard.kTextPlain);
    if (clip?.text != null) setState(() => _code.text = clip!.text!.trim());
  }

  Future<void> _unlock() async {
    final data = context.read<ShopData>();
    final navigator = Navigator.of(context);
    setState(() {
      _busy = true;
      _problem = null;
    });
    try {
      final result = await data.unlock(_code.text);
      if (!mounted) return;
      switch (result) {
        case Unlock.ok:
        case Unlock.unverified:
          unawaited(data.refresh());
          await showSavedCheck(navigator.context, label: context.tr('Unlocked', 'تم الفتح'));
          if (result == Unlock.ok && mounted) await _offerToKeep(data);
          navigator.pop();
        case Unlock.invalid:
          Haptics.problem();
          setState(() => _problem = context.tr(
                'That is not a valid recovery code. Check it against the printed copy: it has 56 letters and digits, in 14 groups of four.',
                'هذا ليس رمز استرداد صالحًا. قارنه بالنسخة المطبوعة: 56 حرفًا ورقمًا في 14 مجموعة من أربعة.',
              ));
        case Unlock.wrongKey:
          setState(() => _problem = context.tr(
                'The code is well-formed but does not open this shop\'s data. Make sure it is this shop\'s code, from the shop PC.',
                'الرمز سليم الشكل لكنه لا يفتح بيانات هذا المحل. تأكد أنه رمز هذا المحل من جهاز المحل.',
              ));
      }
    } on ApiException catch (e) {
      if (mounted) setState(() => _problem = e.message);
    } catch (_) {
      if (mounted) {
        setState(() => _problem = context.tr('Could not reach the cloud. Check your connection and try again.', 'تعذّر الوصول إلى السحابة. تحقق من الاتصال وحاول مجددًا.'));
      }
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  /// An admin opened a branch with its code after the app restarted, so the password is no longer in memory: offer to type it, so
  /// the website and the admin's other phones open this branch with the password too. Skipping keeps the branch open on this phone.
  Future<void> _offerToKeep(ShopData data) async {
    final session = context.read<Session>();
    final key = data.key;
    if (!session.isAdmin || !session.unlocksWithPassword || session.canAddBranchKey || key == null) return;
    final password = TextEditingController();
    final name = _branchName ?? '';
    final typed = await showDialog<String>(
      context: context,
      builder: (ctx) => AlertDialog(
        title: Text(ctx.tr('Open $name everywhere?', 'فتح $name في كل مكان؟')),
        content: Column(mainAxisSize: MainAxisSize.min, children: [
          Text(ctx.tr('Type your password, and the website and your other phones open $name with it too, without the code.',
              'اكتب كلمة المرور، فيفتح الموقع وهواتفك الأخرى $name بها أيضًا دون الرمز.')),
          const SizedBox(height: 12),
          TextField(
            key: const Key('keep-password'),
            controller: password,
            obscureText: true,
            autofocus: true,
            decoration: InputDecoration(labelText: ctx.tr('Password', 'كلمة المرور')),
          ),
        ]),
        actions: [
          TextButton(onPressed: () => Navigator.pop(ctx), child: Text(ctx.tr('Not now', 'ليس الآن'))),
          TextButton(onPressed: () => Navigator.pop(ctx, password.text), child: Text(ctx.tr('Keep it', 'احفظه'))),
        ],
      ),
    );
    password.dispose();
    if (typed == null || typed.isEmpty || !mounted) return;
    final messenger = ScaffoldMessenger.of(context);
    final failed = context.tr('Not kept: check the password. $name stays open on this phone.', 'لم يُحفظ: تحقق من كلمة المرور. يبقى $name مفتوحًا على هذا الهاتف.');
    var kept = false;
    try {
      kept = await session.addBranchKeyWith(key, typed);
    } catch (_) {
      kept = false;
    }
    if (!kept) messenger.showSnackBar(SnackBar(content: Text(failed)));
  }

  Future<void> _unlockWithPassword() async {
    final session = context.read<Session>();
    final data = context.read<ShopData>();
    final navigator = Navigator.of(context);
    if (_password.text.isEmpty) {
      setState(() => _problem = context.tr('Enter your password.', 'أدخل كلمة المرور.'));
      return;
    }
    setState(() {
      _busy = true;
      _problem = null;
    });
    try {
      await session.unlockWithPassword(_password.text);
      if (!mounted) return;
      if (data.hasKey) {
        unawaited(data.refresh());
        await showSavedCheck(navigator.context, label: context.tr('Unlocked', 'تم الفتح'));
        navigator.pop();
      } else {
        // The provider reset this login's password since: the cloud no longer holds the key locked with it. Or, for an admin, this
        // branch was never added: its recovery code opens it once.
        setState(() {
          _withPassword = false;
          _problem = _branchName != null
              ? context.tr('$_branchName is not open for your login yet. Enter its recovery code once.',
                  '$_branchName غير مفتوح لحسابك بعد. أدخل رمز الاسترداد الخاص به مرة واحدة.')
              : context.tr(
            'This login now needs the recovery code. Or set its password again on the shop PC: Settings > Online > Phone logins.',
            'هذا الحساب يحتاج الآن رمز الاسترداد. أو عيّن كلمة مروره مجددًا على جهاز المحل: الإعدادات > Online > حسابات الهاتف.',
          );
        });
      }
    } on ApiException catch (e) {
      Haptics.problem();
      if (mounted) {
        setState(() => _problem = e.status == 401
            ? context.tr('That password is not right.', 'كلمة المرور غير صحيحة.')
            : e.message);
      }
    } catch (_) {
      if (mounted) {
        setState(() => _problem = context.tr('Could not reach the cloud. Check your connection and try again.', 'تعذّر الوصول إلى السحابة. تحقق من الاتصال وحاول مجددًا.'));
      }
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  Widget _unlockButton(VoidCallback onPressed) => FilledButton(
        onPressed: _busy ? null : onPressed,
        child: _busy
            ? const SizedBox(height: 22, width: 22, child: CircularProgressIndicator(strokeWidth: 2.5, color: Colors.white))
            : Text(context.tr('Unlock', 'فتح')),
      );

  Widget _passwordBody() => ListView(
        padding: const EdgeInsets.all(16),
        children: [
          Text(
            context.tr(
              'Type your password to open the shop\'s data on this phone again.',
              'اكتب كلمة المرور لتفتح بيانات المحل على هذا الهاتف مجددًا.',
            ),
            style: const TextStyle(height: 1.5),
          ),
          const SizedBox(height: 16),
          TextField(
            key: const Key('unlock-password'),
            controller: _password,
            enabled: !_busy,
            obscureText: !_showPassword,
            autocorrect: false,
            enableSuggestions: false,
            autofillHints: const [AutofillHints.password],
            onSubmitted: (_) => _unlockWithPassword(),
            decoration: InputDecoration(
              labelText: context.tr('Password', 'كلمة المرور'),
              errorText: _problem,
              errorMaxLines: 5,
              suffixIcon: IconButton(
                tooltip: _showPassword ? context.tr('Hide password', 'إخفاء كلمة المرور') : context.tr('Show password', 'إظهار كلمة المرور'),
                icon: Icon(_showPassword ? Icons.visibility_off_outlined : Icons.visibility_outlined),
                onPressed: () => setState(() => _showPassword = !_showPassword),
              ),
            ),
          ),
          const SizedBox(height: 16),
          _unlockButton(_unlockWithPassword),
          const SizedBox(height: 8),
          TextButton(
            onPressed: _busy ? null : () => setState(() {
              _withPassword = false;
              _problem = null;
            }),
            child: Text(context.tr('Use the recovery code instead', 'استخدم رمز الاسترداد بدلًا من ذلك')),
          ),
          const SizedBox(height: 12),
          Notice(
            icon: Icons.shield_outlined,
            color: Tokens.successBg,
            textColor: Tokens.success,
            text: context.tr(
              'Your password opens the data here, on the phone. It is never sent to Coduo POS or the cloud, which cannot read your data.',
              'كلمة المرور تفتح البيانات هنا على الهاتف. لا تُرسل إلى Coduo POS ولا إلى السحابة، ولا تستطيع السحابة قراءة بياناتك.',
            ),
          ),
        ],
      );

  @override
  Widget build(BuildContext context) {
    if (_withPassword) {
      return Scaffold(
        appBar: AppBar(title: Text(context.tr('Unlock shop data', 'فتح بيانات المحل'), style: const TextStyle(fontWeight: FontWeight.w700))),
        body: _passwordBody(),
      );
    }
    return Scaffold(
      appBar: AppBar(title: Text(context.tr('Recovery code', 'رمز الاسترداد'), style: const TextStyle(fontWeight: FontWeight.w700))),
      body: ListView(
        padding: const EdgeInsets.all(16),
        children: [
          if (_branchName != null)
            Padding(
              padding: const EdgeInsets.only(bottom: 8),
              child: Text(context.tr('Branch: $_branchName', 'الفرع: $_branchName'), style: const TextStyle(fontWeight: FontWeight.w700)),
            ),
          Text(
            context.tr(
              'On the shop PC open Settings > Online > Recovery code. Type it here, or copy it and press Paste.',
              'على جهاز المحل افتح الإعدادات > الأونلاين > رمز الاسترداد. اكتبه هنا، أو انسخه واضغط لصق.',
            ),
            style: const TextStyle(height: 1.5),
          ),
          const SizedBox(height: 16),
          TextField(
            controller: _code,
            enabled: !_busy,
            autocorrect: false,
            enableSuggestions: false,
            textCapitalization: TextCapitalization.characters,
            keyboardType: TextInputType.visiblePassword,
            minLines: 3,
            maxLines: 4,
            textDirection: TextDirection.ltr,
            style: const TextStyle(fontFamily: 'monospace', fontSize: 17, letterSpacing: 1.5),
            decoration: InputDecoration(
              labelText: context.tr('Recovery code', 'رمز الاسترداد'),
              hintText: 'ABCD-EFGH-IJKL-…',
              errorText: _problem,
              errorMaxLines: 5,
            ),
          ),
          Align(
            alignment: AlignmentDirectional.centerEnd,
            child: TextButton.icon(onPressed: _busy ? null : _paste, icon: const Icon(Icons.content_paste, size: 18), label: Text(context.tr('Paste', 'لصق'))),
          ),
          const SizedBox(height: 8),
          _unlockButton(_unlock),
          if (context.read<Session>().unlocksWithPassword)
            TextButton(
              onPressed: _busy ? null : () => setState(() {
                _withPassword = true;
                _problem = null;
              }),
              child: Text(context.tr('Use my password instead', 'استخدم كلمة المرور بدلًا من ذلك')),
            ),
          const SizedBox(height: 20),
          Notice(
            icon: Icons.shield_outlined,
            color: Tokens.successBg,
            textColor: Tokens.success,
            text: context.tr(
              'Your data is encrypted on the shop PC before it is sent. Neither Coduo POS nor the cloud can read it, and nobody can recover this code for you, so keep the printed copy safe.',
              'تُشفَّر بياناتك على جهاز المحل قبل إرسالها. لا يستطيع Coduo POS ولا السحابة قراءتها، ولا يمكن لأحد استرجاع هذا الرمز لك، لذا احفظ النسخة المطبوعة جيدًا.',
            ),
          ),
        ],
      ),
    );
  }
}

