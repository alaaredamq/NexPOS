import 'package:flutter/widgets.dart';

import '../theme.dart';
import 'session.dart' show TokenStore;

/// Light or dark, as under More → Appearance. [system] follows the phone's own setting.
enum AppearanceMode { system, light, dark }

/// Which palette the app uses: the phone's choice (System, the default), or Light or Dark picked in the app and kept on the
/// phone. Listeners are told when the palette should change; ThemeSwitcher (widgets/theme_switch.dart) does the change.
class Appearance extends ChangeNotifier with WidgetsBindingObserver {
  Appearance({required this.store});

  final TokenStore store;
  static const _key = 'appearance';

  AppearanceMode mode = AppearanceMode.system;

  /// Where on the screen the last change was asked for (the button pressed): the new theme spreads out from there.
  Offset? origin;

  bool _watching = false;

  /// Whether the light palette is the one to use now.
  bool get light => switch (mode) {
    AppearanceMode.light => true,
    AppearanceMode.dark => false,
    AppearanceMode.system => WidgetsBinding.instance.platformDispatcher.platformBrightness == Brightness.light,
  };

  /// Picks up the choice from the last launch and puts its palette in place, before the first frame.
  Future<void> restore() async {
    final saved = await store.read(_key);
    mode = AppearanceMode.values.firstWhere((m) => m.name == saved, orElse: () => AppearanceMode.system);
    Tokens.use(light ? Palette.light : Palette.dark);
    if (!_watching) {
      _watching = true;
      WidgetsBinding.instance.addObserver(this);
    }
  }

  Future<void> set(AppearanceMode m, {Offset? from}) async {
    if (m == mode) return;
    mode = m;
    origin = from;
    notifyListeners();
    await store.write(_key, m.name);
  }

  /// The sun/moon button: the other one of light and dark.
  Future<void> toggle({Offset? from}) => set(light ? AppearanceMode.dark : AppearanceMode.light, from: from);

  @override
  void didChangePlatformBrightness() {
    if (mode != AppearanceMode.system) return;
    origin = null;
    notifyListeners();
  }

  @override
  void dispose() {
    if (_watching) WidgetsBinding.instance.removeObserver(this);
    super.dispose();
  }
}
