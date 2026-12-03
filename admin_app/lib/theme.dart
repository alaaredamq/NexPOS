import 'package:flutter/material.dart';
import 'package:flutter/services.dart';

/// One set of the console's colours (Cloud/wwwroot/cloud.css): [dark] is deep space, [light] the console's "morning sky".
/// The names are the old portal ones so every screen keeps working: `navy` is the primary blue, `canvas` a sunken well.
class Palette {
  const Palette({
    required this.isLight,
    required this.navy,
    required this.navyDark,
    required this.navyLight,
    required this.link,
    required this.hi,
    required this.ink,
    required this.ink2,
    required this.muted,
    required this.rail,
    required this.canvas,
    required this.line,
    required this.line2,
    required this.lineBase,
    required this.accent,
    required this.eye,
    required this.data,
    required this.spend,
    required this.ok,
    required this.okBg,
    required this.warn,
    required this.warnBg,
    required this.bad,
    required this.badBg,
    required this.none,
    required this.noneBg,
    required this.fg,
    required this.shadowBase,
    required this.shadowK,
    required this.voidColor,
    required this.deep,
    required this.paper,
    required this.glassTop,
    required this.glassBottom,
    required this.barTop,
    required this.barBottom,
    required this.grad,
    required this.gradGlow,
    required this.onGrad,
    required this.gradText,
    required this.scrim,
    required this.chipOn,
    required this.dialog,
    required this.card,
    required this.surfaceHigh,
    required this.surfaceHighest,
    required this.outline,
    required this.edgeTop,
    required this.edgeMid,
    required this.edgeEnd,
    required this.sky,
    required this.orbs,
    required this.grid,
    required this.starLink,
    required this.starTeal,
    required this.star,
    required this.starK,
    required this.pulseOn,
    required this.pulseBusy,
    required this.introBg,
    required this.introGlow,
    required this.introRing,
    required this.introArc,
    required this.introHint,
  });

  final bool isLight;
  final Color navy, navyDark, navyLight, link, hi, ink, ink2, muted, rail, canvas, line, line2;

  /// The hairline colour at full strength, for lines and tracks that set their own transparency.
  final Color lineBase;
  final Color accent, eye, data, spend, ok, okBg, warn, warnBg, bad, badBg, none, noneBg;

  /// Faint fills laid over glass (white at night, navy by day), always used with a low alpha.
  final Color fg;
  final Color shadowBase;

  /// How strong shadows are: daylight shadows are navy and lighter.
  final double shadowK;
  final Color voidColor, deep, paper, glassTop, glassBottom, barTop, barBottom;
  final LinearGradient grad;
  final Color gradGlow, onGrad;
  final LinearGradient gradText;
  final Color scrim, chipOn, dialog, card, surfaceHigh, surfaceHighest, outline;

  /// A glass panel's hairline: lit at the top left, faint in the middle, tinted at the bottom right.
  final Color edgeTop, edgeMid, edgeEnd;

  /// The room behind every page: the sky's gradient, the three drifting orbs, the grid and the stars (r, g, b).
  final List<Color> sky, orbs;
  final Color grid;
  final (int, int, int) starLink, starTeal, star;
  final double starK;

  /// A lit hour in the 24-hour strip, and a busy one.
  final List<Color> pulseOn, pulseBusy;

  /// The opening: its sky (centre, middle, edge), the glow under the frame, the rings and reticle, the turning arc, the hint.
  final List<Color> introBg;
  final Color introGlow, introRing, introArc, introHint;

  static const dark = Palette(
    isLight: false,
    navy: Color(0xFF6D8DF0),
    navyDark: Color(0xFF4F6FD6),
    navyLight: Color(0x296D8DF0),
    link: Color(0xFFA9BCFF),
    hi: Color(0xFFFFFFFF),
    ink: Color(0xFFEAF0FF),
    ink2: Color(0xFFB9C4E8),
    muted: Color(0xFF8592BD),
    rail: Color(0xFFA9B6DE),
    canvas: Color(0x8C03081A),
    line: Color(0x2696ACFF),
    line2: Color(0x1696ACFF),
    lineBase: Color(0xFF96ACFF),
    accent: Color(0xFF3DDBCB),
    eye: Color(0xFF3DDBCB),
    data: Color(0xFF3DDBCB),
    spend: Color(0xFF8F80FF),
    ok: Color(0xFF4BE3A0),
    okBg: Color(0x1F4BE3A0),
    warn: Color(0xFFFFC15E),
    warnBg: Color(0x21FFC15E),
    bad: Color(0xFFFF6B85),
    badBg: Color(0x21FF6B85),
    none: Color(0xFF8592BD),
    noneBg: Color(0x0FFFFFFF),
    fg: Color(0xFFFFFFFF),
    shadowBase: Color(0xFF000000),
    shadowK: 1,
    voidColor: Color(0xFF040815),
    deep: Color(0xFF070D24),
    paper: Color(0xFF0C1534),
    glassTop: Color(0x8C18224A),
    glassBottom: Color(0x800B1232),
    barTop: Color(0xB3141E46),
    barBottom: Color(0xA60A112C),
    grad: LinearGradient(begin: Alignment(-1, -.6), end: Alignment(1, .6), colors: [Color(0xFF8AA5FF), Color(0xFF5FE6D8)]),
    gradGlow: Color(0xBF3DDBCB),
    onGrad: Color(0xFF051229),
    gradText: LinearGradient(colors: [Color(0xFFFFFFFF), Color(0xFFB8C8FF), Color(0xFF5FE6D8)], stops: [.2, .6, 1]),
    scrim: Color(0x99020510),
    chipOn: Color(0xFF79C3EC),
    dialog: Color(0xF50C1534),
    card: Color(0x99111B40),
    surfaceHigh: Color(0xFF101A3D),
    surfaceHighest: Color(0xFF142046),
    outline: Color(0x4D96ACFF),
    edgeTop: Color(0x33FFFFFF),
    edgeMid: Color(0x08FFFFFF),
    edgeEnd: Color(0x336D8DF0),
    sky: [Color(0xFF050A1C), Color(0xFF081030), Color(0xFF050A1A)],
    orbs: [Color(0x4D6D8DF0), Color(0x333DDBCB), Color(0x298F80FF)],
    grid: Color(0x0D96ACFF),
    starLink: (125, 155, 255),
    starTeal: (61, 219, 203),
    star: (185, 200, 255),
    starK: 1,
    pulseOn: [Color(0xFF67F0E2), Color(0xFF1AA596)],
    pulseBusy: [Color(0xFFC4FFF8), Color(0xFF3DDBCB)],
    introBg: [Color(0xFF16295F), Color(0xFF0A1438), Color(0xFF040815)],
    introGlow: Color(0xFF7D9BFF),
    introRing: Color(0xFF6D8DF0),
    introArc: Color(0xFF3DDBCB),
    introHint: Color(0x8CA9B6DE),
  );

  static const light = Palette(
    isLight: true,
    navy: Color(0xFF1E3A8A),
    navyDark: Color(0xFF162C6B),
    navyLight: Color(0x141E3A8A),
    link: Color(0xFF1E3A8A),
    hi: Color(0xFF0B1633),
    ink: Color(0xFF0B1633),
    ink2: Color(0xFF3B4A72),
    muted: Color(0xFF5E6B8C),
    rail: Color(0xFF3B4A72),
    canvas: Color(0xE6FFFFFF),
    line: Color(0x211E3A8A),
    line2: Color(0x141E3A8A),
    lineBase: Color(0xFF1E3A8A),
    accent: Color(0xFF0E9A8D),
    eye: Color(0xFF12B5A5),
    data: Color(0xFF0E9A8D),
    spend: Color(0xFF5B6FD6),
    ok: Color(0xFF138A4B),
    okBg: Color(0x1A138A4B),
    warn: Color(0xFF9A5A00),
    warnBg: Color(0x29E0A526),
    bad: Color(0xFFB92F2F),
    badBg: Color(0x17B92F2F),
    none: Color(0xFF5E6B8C),
    noneBg: Color(0x0D0B1633),
    fg: Color(0xFF0B1633),
    shadowBase: Color(0xFF1E3A8A),
    shadowK: .55,
    voidColor: Color(0xFFEEF2FB),
    deep: Color(0xFFE6ECF9),
    paper: Color(0xFFFFFFFF),
    glassTop: Color(0xC7FFFFFF),
    glassBottom: Color(0x99FFFFFF),
    barTop: Color(0xE0FFFFFF),
    barBottom: Color(0xBFFFFFFF),
    grad: LinearGradient(
      begin: Alignment(-1, -.6),
      end: Alignment(1, .6),
      colors: [Color(0xFF1E3A8A), Color(0xFF2A56C6), Color(0xFF1795A6)],
      stops: [0, .6, 1],
    ),
    gradGlow: Color(0xBF1E3A8A),
    onGrad: Color(0xFFFFFFFF),
    gradText: LinearGradient(colors: [Color(0xFF0B1633), Color(0xFF1E3A8A), Color(0xFF0E9A8D)], stops: [.25, .65, 1]),
    scrim: Color(0x590B1633),
    chipOn: Color(0xFF1E3A8A),
    dialog: Color(0xFAFFFFFF),
    card: Color(0xA8FFFFFF),
    surfaceHigh: Color(0xFFF3F6FD),
    surfaceHighest: Color(0xFFE9EEF9),
    outline: Color(0x471E3A8A),
    edgeTop: Color(0xFFFFFFFF),
    edgeMid: Color(0x1F1E3A8A),
    edgeEnd: Color(0x2E1E3A8A),
    sky: [Color(0xFFF4F7FD), Color(0xFFE9EEFA), Color(0xFFF2F5FC)],
    orbs: [Color(0x476D8DF0), Color(0x3D3DDBCB), Color(0x298F80FF)],
    grid: Color(0x0E1E3A8A),
    starLink: (30, 58, 138),
    starTeal: (14, 154, 141),
    star: (30, 58, 138),
    starK: .85,
    pulseOn: [Color(0xFF2FD1C1), Color(0xFF0E9A8D)],
    pulseBusy: [Color(0xFF14B8A6), Color(0xFF0A6F66)],
    introBg: [Color(0xFFFFFFFF), Color(0xFFEDF2FC), Color(0xFFDDE5F6)],
    introGlow: Color(0xFF2A56C6),
    introRing: Color(0xFF1E3A8A),
    introArc: Color(0xFF0E9A8D),
    introHint: Color(0x993B4A72),
  );
}

/// The colours in use right now (the palette [Appearance] picked) and the console's type and easing. Colours are read when a
/// widget builds or paints, so a theme change rebuilds and repaints everything (see ThemeSwitcher in widgets/theme_switch.dart).
class Tokens {
  static Palette _p = Palette.dark;
  static Palette get palette => _p;
  static void use(Palette p) => _p = p;
  static bool get isLight => _p.isLight;

  static Color get navy => _p.navy; // --teal: primary actions, the logo frame
  static Color get navyDark => _p.navyDark;
  static Color get navyLight => _p.navyLight; // --teal-l
  static Color get link => _p.link; // --teal-d: links and hover text
  static Color get hi => _p.hi; // the brightest text: names, titles, big figures
  static Color get ink => _p.ink;
  static Color get ink2 => _p.ink2;
  static Color get muted => _p.muted;
  static Color get rail => _p.rail;
  static Color get canvas => _p.canvas; // a sunken well: inputs, codes, keys
  static Color get line => _p.line; // hairlines
  static Color get line2 => _p.line2; // fainter hairlines
  static Color get lineBase => _p.lineBase;
  static Color get accent => _p.accent; // --tag: the logo eyes, the glow
  static Color get eye => _p.eye; // the logo's eyes
  static Color get data => _p.data;
  static Color get spend => _p.spend;
  static Color get ok => _p.ok;
  static Color get okBg => _p.okBg;
  static Color get warn => _p.warn;
  static Color get warnBg => _p.warnBg;
  static Color get bad => _p.bad;
  static Color get badBg => _p.badBg;
  static Color get none => _p.none;
  static Color get noneBg => _p.noneBg;
  static Color get fg => _p.fg;
  static Color get voidColor => _p.voidColor;
  static Color get deep => _p.deep;
  static Color get paper => _p.paper; // solid glass: sheets, dialogs, menus
  static Color get glassTop => _p.glassTop;
  static Color get glassBottom => _p.glassBottom;
  static Color get onGrad => _p.onGrad; // text on the gradient
  static LinearGradient get grad => _p.grad;
  static LinearGradient get gradText => _p.gradText;

  /// A shadow of [alpha] (0 to 255, as written for the night): black at night, a lighter navy by day.
  static Color shade(int alpha) => _p.shadowBase.withAlpha((alpha * _p.shadowK).round());

  /// The console's type, bundled (assets/fonts): Geist for everything, Geist Mono for the small capitals.
  static const sans = 'Geist';
  static const mono = 'GeistMono';
  static const monoFallback = ['Menlo', 'Roboto Mono', 'monospace'];

  /// cubic-bezier(.2, .8, .2, 1): the console's one easing.
  static const ease = Cubic(.2, .8, .2, 1);
}

/// Small mono capitals, like the console's card headings and HUD.
TextStyle monoCaps({double size = 11.5, Color? color, double spacing = 1.6, FontWeight weight = FontWeight.w500}) => TextStyle(
      fontFamily: Tokens.mono,
      fontFamilyFallback: Tokens.monoFallback,
      fontSize: size,
      letterSpacing: spacing,
      fontWeight: weight,
      color: color ?? Tokens.ink2,
    );

ThemeData buildTheme() {
  final p = Tokens.palette;
  final brightness = p.isLight ? Brightness.light : Brightness.dark;
  final scheme = ColorScheme.fromSeed(seedColor: Tokens.navy, brightness: brightness).copyWith(
    primary: Tokens.navy,
    onPrimary: Tokens.onGrad,
    secondary: Tokens.accent,
    onSecondary: Tokens.onGrad,
    surface: Tokens.paper,
    onSurface: Tokens.ink,
    onSurfaceVariant: Tokens.ink2,
    surfaceContainerLowest: Tokens.deep,
    surfaceContainerLow: Tokens.paper,
    surfaceContainer: Tokens.paper,
    surfaceContainerHigh: p.surfaceHigh,
    surfaceContainerHighest: p.surfaceHighest,
    outline: p.outline,
    outlineVariant: Tokens.line,
    error: Tokens.bad,
    surfaceTint: Colors.transparent,
  );
  const radius = BorderRadius.all(Radius.circular(12));
  final base = ThemeData(brightness: brightness, useMaterial3: true);
  return ThemeData(
    useMaterial3: true,
    brightness: brightness,
    fontFamily: Tokens.sans,
    colorScheme: scheme,
    // The space background is drawn once, behind every page (main.dart), so pages are see-through.
    scaffoldBackgroundColor: Colors.transparent,
    canvasColor: Tokens.paper,
    splashFactory: InkSparkle.splashFactory,
    textTheme: base.textTheme.apply(fontFamily: Tokens.sans, bodyColor: Tokens.ink, displayColor: Tokens.hi),
    pageTransitionsTheme: const PageTransitionsTheme(builders: {
      TargetPlatform.android: ConsolePageTransitions(),
      TargetPlatform.iOS: ConsolePageTransitions(),
    }),
    appBarTheme: AppBarTheme(
      backgroundColor: Colors.transparent,
      foregroundColor: Tokens.ink,
      surfaceTintColor: Colors.transparent,
      elevation: 0,
      scrolledUnderElevation: 0,
      systemOverlayStyle: systemBars(),
      titleTextStyle: TextStyle(fontFamily: Tokens.sans, color: Tokens.hi, fontSize: 19, fontWeight: FontWeight.w600, letterSpacing: -.2),
    ),
    inputDecorationTheme: InputDecorationTheme(
      filled: true,
      fillColor: Tokens.canvas,
      border: OutlineInputBorder(borderRadius: radius, borderSide: BorderSide(color: Tokens.lineBase.withAlpha(p.isLight ? 0x38 : 0x33))),
      enabledBorder: OutlineInputBorder(borderRadius: radius, borderSide: BorderSide(color: Tokens.lineBase.withAlpha(p.isLight ? 0x38 : 0x33))),
      focusedBorder: OutlineInputBorder(borderRadius: radius, borderSide: BorderSide(color: Tokens.accent, width: 1.5)),
      errorBorder: OutlineInputBorder(borderRadius: radius, borderSide: BorderSide(color: Tokens.bad)),
      labelStyle: TextStyle(fontFamily: Tokens.sans, color: Tokens.muted),
      floatingLabelStyle: TextStyle(fontFamily: Tokens.sans, color: Tokens.accent),
      hintStyle: TextStyle(fontFamily: Tokens.sans, color: Tokens.muted.withAlpha(0xB3)),
      helperStyle: TextStyle(fontFamily: Tokens.sans, color: Tokens.muted),
      prefixIconColor: WidgetStateColor.resolveWith((s) => s.contains(WidgetState.focused) ? Tokens.accent : Tokens.muted),
      suffixIconColor: Tokens.muted,
      contentPadding: const EdgeInsets.symmetric(horizontal: 14, vertical: 14),
    ),
    // Primary buttons are light on glass: the blue-to-teal gradient with a teal glow, dark text.
    filledButtonTheme: FilledButtonThemeData(
      style: FilledButton.styleFrom(
        minimumSize: const Size(64, 48),
        shape: const RoundedRectangleBorder(borderRadius: radius),
        textStyle: const TextStyle(fontFamily: Tokens.sans, fontSize: 15, fontWeight: FontWeight.w600),
        backgroundColor: Colors.transparent,
        disabledBackgroundColor: Colors.transparent,
        foregroundColor: Tokens.onGrad,
        disabledForegroundColor: Tokens.onGrad,
        overlayColor: Colors.white, // a sheen on the gradient in both themes
        backgroundBuilder: (context, states, child) => _GradientFill(states: states, child: child),
      ),
    ),
    outlinedButtonTheme: OutlinedButtonThemeData(
      style: OutlinedButton.styleFrom(
        minimumSize: const Size(48, 44),
        foregroundColor: Tokens.ink,
        backgroundColor: Tokens.noneBg,
        side: BorderSide(color: Tokens.line),
        shape: const RoundedRectangleBorder(borderRadius: radius),
        textStyle: const TextStyle(fontFamily: Tokens.sans, fontSize: 14, fontWeight: FontWeight.w600),
        overlayColor: Tokens.navy,
      ),
    ),
    textButtonTheme: TextButtonThemeData(style: TextButton.styleFrom(foregroundColor: Tokens.link, overlayColor: Tokens.navy)),
    iconButtonTheme: IconButtonThemeData(style: IconButton.styleFrom(foregroundColor: Tokens.ink2, disabledForegroundColor: Tokens.muted.withAlpha(0x55))),
    chipTheme: ChipThemeData(
      side: BorderSide(color: Tokens.line),
      shape: const StadiumBorder(),
      showCheckmark: false,
      padding: const EdgeInsets.symmetric(horizontal: 6, vertical: 6),
      color: WidgetStateColor.resolveWith((s) => s.contains(WidgetState.selected) ? p.chipOn : (p.isLight ? const Color(0xB3FFFFFF) : const Color(0x0AFFFFFF))),
      // Chips resolve the label's colour by state, not the whole style: dark on the selected chip, soft blue-white otherwise.
      labelStyle: TextStyle(
        fontFamily: Tokens.sans,
        fontWeight: FontWeight.w500,
        fontSize: 14,
        color: WidgetStateColor.resolveWith((s) => s.contains(WidgetState.selected) ? Tokens.onGrad : Tokens.ink2),
      ),
    ),
    cardTheme: CardThemeData(
      color: p.card,
      elevation: 0,
      margin: EdgeInsets.zero,
      shape: RoundedRectangleBorder(borderRadius: BorderRadius.all(Radius.circular(18)), side: BorderSide(color: Tokens.line)),
    ),
    listTileTheme: ListTileThemeData(
      iconColor: Tokens.ink2,
      textColor: Tokens.ink,
      subtitleTextStyle: TextStyle(fontFamily: Tokens.sans, color: Tokens.muted, fontSize: 13.5),
    ),
    dialogTheme: DialogThemeData(
      backgroundColor: p.dialog,
      shape: RoundedRectangleBorder(borderRadius: BorderRadius.all(Radius.circular(22)), side: BorderSide(color: Tokens.line)),
      titleTextStyle: TextStyle(fontFamily: Tokens.sans, color: Tokens.hi, fontSize: 21, fontWeight: FontWeight.w600),
      contentTextStyle: TextStyle(fontFamily: Tokens.sans, color: Tokens.ink2, fontSize: 15, height: 1.45),
    ),
    bottomSheetTheme: BottomSheetThemeData(
      backgroundColor: Tokens.paper,
      modalBackgroundColor: Tokens.paper,
      dragHandleColor: Tokens.lineBase.withAlpha(0x55),
      shape: RoundedRectangleBorder(borderRadius: BorderRadius.vertical(top: Radius.circular(26)), side: BorderSide(color: Tokens.line)),
      modalBarrierColor: p.scrim,
    ),
    popupMenuTheme: PopupMenuThemeData(
      color: Tokens.paper,
      shape: RoundedRectangleBorder(borderRadius: BorderRadius.all(Radius.circular(14)), side: BorderSide(color: Tokens.line)),
      textStyle: TextStyle(fontFamily: Tokens.sans, color: Tokens.ink, fontSize: 15),
    ),
    snackBarTheme: SnackBarThemeData(
      backgroundColor: Tokens.paper,
      contentTextStyle: TextStyle(fontFamily: Tokens.sans, color: Tokens.ink, fontSize: 14.5, fontWeight: FontWeight.w500),
      actionTextColor: Tokens.accent,
      behavior: SnackBarBehavior.floating,
      shape: RoundedRectangleBorder(borderRadius: BorderRadius.all(Radius.circular(14)), side: BorderSide(color: Tokens.accent.withAlpha(0x55))),
    ),
    progressIndicatorTheme: ProgressIndicatorThemeData(color: Tokens.accent, linearTrackColor: Tokens.noneBg, refreshBackgroundColor: Tokens.paper),
    switchTheme: SwitchThemeData(
      thumbColor: WidgetStateColor.resolveWith((s) => s.contains(WidgetState.selected) ? Tokens.onGrad : Tokens.muted),
      trackColor: WidgetStateColor.resolveWith((s) => s.contains(WidgetState.selected) ? Tokens.accent : Tokens.noneBg),
    ),
    radioTheme: RadioThemeData(fillColor: WidgetStateColor.resolveWith((s) => s.contains(WidgetState.selected) ? Tokens.accent : Tokens.muted)),
    checkboxTheme: CheckboxThemeData(
      fillColor: WidgetStateColor.resolveWith((s) => s.contains(WidgetState.selected) ? Tokens.accent : Colors.transparent),
      checkColor: WidgetStatePropertyAll(Tokens.onGrad),
    ),
    expansionTileTheme: ExpansionTileThemeData(iconColor: Tokens.accent, collapsedIconColor: Tokens.muted),
    dividerTheme: DividerThemeData(color: Tokens.line2, space: 1, thickness: 1),
    tooltipTheme: TooltipThemeData(
      decoration: BoxDecoration(color: Tokens.paper, borderRadius: BorderRadius.all(Radius.circular(10)), border: Border.fromBorderSide(BorderSide(color: Tokens.line))),
      textStyle: TextStyle(fontFamily: Tokens.sans, color: Tokens.ink, fontSize: 13),
    ),
    textSelectionTheme: TextSelectionThemeData(cursorColor: Tokens.accent, selectionColor: Tokens.accent.withAlpha(0x59), selectionHandleColor: Tokens.accent),
  );
}

/// The phone's status and navigation bars: light icons at night, dark ones by day, on the page's own colour.
SystemUiOverlayStyle systemBars() => SystemUiOverlayStyle(
      statusBarColor: Colors.transparent,
      statusBarIconBrightness: Tokens.isLight ? Brightness.dark : Brightness.light,
      statusBarBrightness: Tokens.isLight ? Brightness.light : Brightness.dark,
      systemNavigationBarColor: Tokens.voidColor,
      systemNavigationBarIconBrightness: Tokens.isLight ? Brightness.dark : Brightness.light,
    );

/// A red-on-glass button for things that cannot be undone (the console's `.btn.danger`).
ButtonStyle dangerButton() => FilledButton.styleFrom(
      foregroundColor: Tokens.bad,
      backgroundBuilder: (context, states, child) => DecoratedBox(
        decoration: BoxDecoration(
          color: states.contains(WidgetState.pressed) ? Tokens.bad.withAlpha(0x33) : (Tokens.isLight ? const Color(0xB3FFFFFF) : Tokens.bad.withAlpha(0x14)),
          borderRadius: const BorderRadius.all(Radius.circular(12)),
          border: Border.all(color: Tokens.bad.withAlpha(Tokens.isLight ? 0x4D : 0x66)),
        ),
        child: child,
      ),
    );

class _GradientFill extends StatelessWidget {
  const _GradientFill({required this.states, this.child});
  final Set<WidgetState> states;
  final Widget? child;

  @override
  Widget build(BuildContext context) {
    final off = states.contains(WidgetState.disabled);
    final pressed = states.contains(WidgetState.pressed);
    return AnimatedOpacity(
      opacity: off ? .45 : 1,
      duration: const Duration(milliseconds: 200),
      child: AnimatedContainer(
        duration: const Duration(milliseconds: 250),
        curve: Tokens.ease,
        decoration: BoxDecoration(
          gradient: Tokens.grad,
          borderRadius: const BorderRadius.all(Radius.circular(12)),
          boxShadow: off
              ? const []
              : [BoxShadow(color: Tokens.palette.gradGlow, blurRadius: pressed ? 34 : 26, offset: const Offset(0, 10), spreadRadius: pressed ? -8 : -12)],
        ),
        foregroundDecoration: BoxDecoration(
          borderRadius: const BorderRadius.all(Radius.circular(12)),
          gradient: const LinearGradient(begin: Alignment.topCenter, end: Alignment.bottomCenter, colors: [Color(0x40FFFFFF), Color(0x00FFFFFF)], stops: [0, .5]),
        ),
        child: child,
      ),
    );
  }
}

/// Moving between pages: the new one rises into place and sharpens, the old one sinks back and fades (the console's page swap).
/// Pages are see-through over one shared background, so the two cross-fade rather than slide over each other.
class ConsolePageTransitions extends PageTransitionsBuilder {
  const ConsolePageTransitions();

  @override
  Widget buildTransitions<T>(PageRoute<T> route, BuildContext context, Animation<double> animation, Animation<double> secondaryAnimation, Widget child) {
    final inC = CurvedAnimation(parent: animation, curve: Tokens.ease, reverseCurve: Curves.easeIn);
    final outC = CurvedAnimation(parent: secondaryAnimation, curve: Tokens.ease, reverseCurve: Curves.easeIn);
    return AnimatedBuilder(
      animation: Listenable.merge([inC, outC]),
      child: child,
      builder: (context, child) {
        final a = inC.value, b = outC.value;
        final opacity = (a * (1 - b)).clamp(0.0, 1.0);
        return IgnorePointer(
          ignoring: b > 0.01,
          child: Opacity(
            opacity: opacity,
            child: Transform.translate(
              offset: Offset(0, 28 * (1 - a) - 10 * b),
              child: Transform.scale(scale: (0.97 + 0.03 * a) * (1 - 0.03 * b), child: child),
            ),
          ),
        );
      },
    );
  }
}
