import 'package:flutter/material.dart';
import 'package:flutter_localizations/flutter_localizations.dart';
import 'package:provider/provider.dart';

import 'screens/home_screen.dart';
import 'screens/sign_in_screen.dart';
import 'state/appearance.dart';
import 'state/session.dart';
import 'theme.dart';
import 'widgets/fx.dart';
import 'widgets/opening.dart';
import 'widgets/theme_switch.dart';

Future<void> main() async {
  WidgetsFlutterBinding.ensureInitialized();
  const store = SecureTokenStore();
  final session = Session(store: store);
  final appearance = Appearance(store: store);
  await Future.wait([session.restore(), appearance.restore()]);
  runApp(AdminApp(session: session, appearance: appearance));
}

/// Coduo Admin: the provider's console (/console) on a phone. Clients, their Online plan, branches, phone logins, licences and the books.
class AdminApp extends StatelessWidget {
  AdminApp({super.key, required this.session, Appearance? appearance}) : appearance = appearance ?? Appearance(store: MemoryTokenStore());

  final Session session;

  /// Light or dark (More → Appearance). Tests leave it out: they run in the dark palette, as before.
  final Appearance appearance;

  @override
  Widget build(BuildContext context) {
    return MultiProvider(
      providers: [
        ChangeNotifierProvider<Session>.value(value: session),
        ChangeNotifierProvider<Appearance>.value(value: appearance),
      ],
      child: Consumer<Session>(
        builder: (context, session, _) => MaterialApp(
          title: 'Coduo Admin',
          debugShowCheckedModeBanner: false,
          theme: buildTheme(),
          // A theme change is carried out by ThemeSwitcher (the new theme spreads in a circle), not by Material's cross-fade.
          themeAnimationDuration: Duration.zero,
          color: Tokens.voidColor,
          // One space background under every page (like the console's), so it never restarts when pages change; the finger
          // tracker lets the stars, the logo's eyes and the glass edges react to touch. The opening plays over it all once, at
          // launch, and ThemeSwitcher carries out a change between light and dark.
          builder: (context, child) => ThemeSwitcher(
            appearance: appearance,
            child: FingerTracker(
              child: ColoredBox(
                color: Tokens.voidColor,
                child: Opening(background: const SpaceBackground(), child: child ?? const SizedBox.shrink()),
              ),
            ),
          ),
          supportedLocales: const [Locale('en')],
          localizationsDelegates: const [
            GlobalMaterialLocalizations.delegate,
            GlobalWidgetsLocalizations.delegate,
            GlobalCupertinoLocalizations.delegate,
          ],
          // A new key on sign-in/out drops every pushed page, so nothing of the last session stays on screen.
          home: session.signedIn ? HomeScreen(key: ValueKey(session.me?.username)) : const SignInScreen(),
        ),
      ),
    );
  }
}
