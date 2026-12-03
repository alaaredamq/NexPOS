// The opening, as the console plays it (cloud-console/src/Intro.tsx): the cloud draws itself, its eyes pop open, blink, the
// right one winks while the cloud tilts, then the cloud becomes a window onto the app and the camera flies in through it.
// About 4.5 s; a tap skips ahead. The app underneath is built from the start but holds still (its animations wait) until the
// window opens, so the cards rise in just as they come into view through it.
import 'dart:math' as math;
import 'dart:ui' as ui;

import 'package:flutter/material.dart';
import 'package:flutter/scheduler.dart';

import '../theme.dart';
import 'fx.dart';

double _span(double t, double a, double b) => ((t - a) / (b - a)).clamp(0.0, 1.0);
double _out(double t) => 1 - math.pow(1 - t, 3).toDouble();
double _inOut(double t) => t < .5 ? 4 * t * t * t : 1 - math.pow(-2 * t + 2, 3) / 2;
double _back(double t) => 1 + 2.9 * math.pow(t - 1, 3) + 1.9 * math.pow(t - 1, 2);
double _ease(double t) => Tokens.ease.transform(t);

/// The point between the eyes, in the opening's units: the camera flies in there.
const _oy = -12 + 1.64 * .95;
const _rings = [300.0, 1000.0, 2300.0];
const _opens = 2750.0; // the cloud starts to become a window
const _ends = 4480.0;

/// Plays the opening over [child] once, when the app starts. [background] is the room behind the pages; it shows through the
/// window too. Skipped when the phone asks for less motion, and under `flutter test`.
class Opening extends StatefulWidget {
  const Opening({super.key, required this.background, required this.child, this.stillAt});
  final Widget background;
  final Widget child;

  /// Shows the opening stopped at this moment (ms) instead of playing it: for screenshot tests.
  @visibleForTesting
  final double? stillAt;

  @override
  State<Opening> createState() => _OpeningState();
}

class _OpeningState extends State<Opening> with SingleTickerProviderStateMixin {
  late final Ticker _ticker = createTicker(_tick);
  final _t = ValueNotifier<double>(0);
  Duration _last = Duration.zero;
  double _speed = 1;
  bool _decided = false, _open = false, _done = false;

  @override
  void didChangeDependencies() {
    super.didChangeDependencies();
    if (_decided) return;
    _decided = true;
    if (widget.stillAt != null) {
      _t.value = widget.stillAt!;
      _open = _t.value >= _opens;
    } else if (ambientOn(context)) {
      _ticker.start();
    } else {
      _open = _done = true;
      _t.value = _ends;
    }
  }

  void _tick(Duration elapsed) {
    final dt = math.min(64.0, (elapsed - _last).inMicroseconds / 1000) * _speed;
    _last = elapsed;
    final t = _t.value + dt;
    _t.value = math.min(t, _ends);
    if (!_open && t >= _opens) setState(() => _open = true);
    if (t >= _ends) {
      _ticker.stop();
      setState(() => _done = true);
    }
  }

  void _skip() {
    if (_t.value < 2700) _t.value = 2700;
    _speed = 1.7;
  }

  @override
  void dispose() {
    _ticker.dispose();
    _t.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final size = MediaQuery.sizeOf(context);
    final unit = math.min(size.width, size.height) / 200;
    // The same widgets wrap the app before, during and after, so nothing in it restarts when the opening ends.
    final app = TickerMode(
      enabled: _open,
      child: Stack(
        fit: StackFit.expand,
        children: [
          widget.background,
          ValueListenableBuilder<double>(
            valueListenable: _t,
            child: widget.child,
            builder: (context, t, child) => Transform.scale(scale: .86 + .14 * _out(_span(t, 3150, 4450)), origin: Offset(0, _oy * unit), child: child),
          ),
        ],
      ),
    );
    return Stack(
      fit: StackFit.expand,
      children: [
        app,
        if (!_done)
          Positioned.fill(
            child: GestureDetector(
              behavior: HitTestBehavior.opaque,
              onTapDown: (_) => _skip(),
              child: ValueListenableBuilder<double>(
                valueListenable: _t,
                // Above the pages, so no Material text style reaches here: set a plain one.
                builder: (context, t, _) => DefaultTextStyle(
                  style: const TextStyle(fontFamily: Tokens.sans, decoration: TextDecoration.none),
                  child: Stack(
                    fit: StackFit.expand,
                    children: [
                      CustomPaint(painter: _OpeningPainter(t, Tokens.palette)),
                      _Word(t: t, unit: unit, size: size),
                      _Hint(t: t),
                    ],
                  ),
                ),
              ),
            ),
          ),
      ],
    );
  }
}

/// "CODUO" over "— CLOUD —": it sharpens in and closes up as the eyes open, and blurs away before the window opens.
class _Word extends StatelessWidget {
  const _Word({required this.t, required this.unit, required this.size});
  final double t, unit;
  final Size size;

  @override
  Widget build(BuildContext context) {
    final inP = _ease(_span(t, 1050, 1950));
    final closeUp = _ease(_span(t, 1050, 2450));
    final outP = _ease(_span(t, 2650, 3100));
    final opacity = inP * (1 - outP);
    if (opacity <= 0.001) return const SizedBox.shrink();
    final blur = 12 * (1 - inP) + 8 * outP;
    final big = 200 * unit * .062, small = 200 * unit * .026;
    final spacing = (.9 - .6 * closeUp) * big;
    final glow = Tokens.isLight ? null : [Shadow(color: Tokens.accent.withAlpha(0xB3), blurRadius: 18)];
    Widget line() => Container(
      width: 3.2 * small,
      height: 2,
      decoration: BoxDecoration(
        color: Tokens.accent,
        borderRadius: BorderRadius.circular(2),
        boxShadow: Tokens.isLight ? null : [BoxShadow(color: Tokens.accent, blurRadius: 10)],
      ),
    );
    Widget word = Column(
      mainAxisSize: MainAxisSize.min,
      children: [
        Padding(
          padding: EdgeInsets.only(left: spacing),
          child: Text(
            'CODUO',
            style: TextStyle(fontFamily: Tokens.sans, fontSize: big, height: 1, fontWeight: FontWeight.w600, letterSpacing: spacing, color: Tokens.hi),
          ),
        ),
        SizedBox(height: .7 * small),
        Row(
          mainAxisSize: MainAxisSize.min,
          children: [
            line(),
            SizedBox(width: .9 * small),
            Padding(
              padding: EdgeInsets.only(left: .5 * small),
              child: Text(
                'CLOUD',
                style: TextStyle(
                  fontFamily: Tokens.sans,
                  fontSize: small,
                  height: 1,
                  fontWeight: FontWeight.w500,
                  letterSpacing: .5 * small,
                  color: Tokens.accent,
                  shadows: glow,
                ),
              ),
            ),
            SizedBox(width: .9 * small),
            line(),
          ],
        ),
      ],
    );
    if (blur > .05) {
      word = ImageFiltered(imageFilter: ui.ImageFilter.blur(sigmaX: blur, sigmaY: blur), child: word);
    }
    return Positioned(
      left: 0,
      right: 0,
      top: size.height / 2 + 200 * unit * .1,
      child: IgnorePointer(
        child: Opacity(
          opacity: opacity,
          child: Transform.translate(
            offset: Offset(0, 16 * outP),
            child: Transform.scale(
              scale: 1 - .04 * outP,
              child: Center(child: word),
            ),
          ),
        ),
      ),
    );
  }
}

class _Hint extends StatelessWidget {
  const _Hint({required this.t});
  final double t;

  @override
  Widget build(BuildContext context) {
    final opacity = _span(t, 1050, 1850) * (1 - _span(t, 2650, 2950));
    if (opacity <= 0.001) return const SizedBox.shrink();
    return Positioned(
      left: 0,
      right: 0,
      bottom: 28 + MediaQuery.paddingOf(context).bottom,
      child: Opacity(
        opacity: opacity,
        child: Text(
          'TAP TO SKIP',
          textAlign: TextAlign.center,
          style: monoCaps(size: 10.5, spacing: 3.2, color: Tokens.palette.introHint),
        ),
      ),
    );
  }
}

/// The opening's picture at time [t] (ms), in a 200 × 200 box centred on the screen (the console's viewBox -100 -100 200 200).
class _OpeningPainter extends CustomPainter {
  _OpeningPainter(this.t, this.p);
  final double t;
  final Palette p;

  static final Path _cloud = cloudPath();
  static final Path _dashed = _dashedCircle(56, .7, 2.6);

  static Path _dashedCircle(double r, double dash, double gap) {
    final full = Path()..addOval(Rect.fromCircle(center: const Offset(0, -10), radius: r));
    final out = Path();
    for (final m in full.computeMetrics()) {
      for (var d = 0.0; d < m.length; d += dash + gap) {
        out.addPath(m.extractPath(d, math.min(d + dash, m.length)), Offset.zero);
      }
    }
    return out;
  }

  /// The zoom: around the point between the eyes, it backs off a touch, then flies in (60 times closer).
  double get _zoom {
    final fly = _span(t, 3150, 4450);
    return fly > 0 ? .93 * math.pow(60, _inOut(fly)).toDouble() : 1 - .07 * _out(_span(t, 2850, 3150));
  }

  void _zoomed(Canvas canvas) {
    canvas.translate(0, _oy);
    canvas.scale(_zoom);
    canvas.translate(0, -_oy);
  }

  @override
  void paint(Canvas canvas, Size size) {
    final unit = math.min(size.width, size.height) / 200;
    final c = size.center(Offset.zero);
    canvas.save();
    canvas.translate(c.dx, c.dy);
    canvas.scale(unit);
    final view = Rect.fromLTWH(-c.dx / unit - 2, -c.dy / unit - 2, size.width / unit + 4, size.height / unit + 4);

    // The sky, the rings and the reticle, all on one layer with the cloud-shaped window cut out of it.
    canvas.saveLayer(view, Paint());
    canvas.drawRect(view, Paint()..color = p.voidColor);
    canvas.drawRect(
      view,
      Paint()
        ..shader = ui.Gradient.radial(const Offset(0, -10), 190, p.introBg, const [0, .38, 1])
        ..color = Color.fromRGBO(0, 0, 0, _span(t, 0, 300)),
    );
    final ringColours = p.isLight ? [p.introRing, p.introRing, p.introRing] : [p.introArc, p.introRing, p.introArc];
    for (var n = 0; n < 3; n++) {
      final q = _span(t, _rings[n], _rings[n] + 1800);
      if (q <= 0 || q >= 1) continue;
      canvas.drawCircle(
        const Offset(0, -10),
        30 + 115 * _out(q),
        Paint()
          ..style = PaintingStyle.stroke
          ..strokeWidth = .35
          ..color = ringColours[n].withValues(alpha: .55 * (1 - q)),
      );
    }
    final reticle = .85 * _span(t, 450, 1200) * (1 - _span(t, 2700, 3000));
    if (reticle > 0) {
      canvas.save();
      _turn(canvas, t * .018);
      canvas.drawPath(
        _dashed,
        Paint()
          ..style = PaintingStyle.stroke
          ..strokeWidth = .45
          ..color = p.introRing.withValues(alpha: reticle),
      );
      canvas.drawCircle(
        const Offset(0, -10),
        62,
        Paint()
          ..style = PaintingStyle.stroke
          ..strokeWidth = .25
          ..color = p.introRing.withValues(alpha: .5 * reticle),
      );
      canvas.restore();
      canvas.save();
      _turn(canvas, -t * .09);
      final arc = Paint()
        ..style = PaintingStyle.stroke
        ..strokeCap = StrokeCap.round;
      final ring = Rect.fromCircle(center: const Offset(0, -10), radius: 62);
      // The two arcs of the console's reticle: the top one bright, the bottom one fainter.
      canvas.drawArc(
        ring,
        -math.pi / 2 - .7853,
        1.5707,
        false,
        arc
          ..strokeWidth = .9
          ..color = p.introArc.withValues(alpha: reticle),
      );
      canvas.drawArc(
        ring,
        math.pi / 2 - .7853,
        1.5707,
        false,
        arc
          ..strokeWidth = .5
          ..color = p.introArc.withValues(alpha: .6 * reticle),
      );
      canvas.restore();
    }
    final window = _inOut(_span(t, 2750, 3150));
    if (window > 0) {
      canvas.save();
      _zoomed(canvas);
      _cloudFrame(canvas);
      canvas.drawPath(
        _cloud,
        Paint()
          ..blendMode = BlendMode.dstOut
          ..color = Color.fromRGBO(0, 0, 0, window),
      );
      canvas.restore();
    }
    canvas.restore(); // the layer

    // The cloud itself, over everything: it draws itself in, leans as it winks, and flies past.
    canvas.save();
    _zoomed(canvas);
    final lean = math.sin(math.pi * _span(t, 2180, 2760));
    canvas.translate(0, -2.2 * lean);
    _turn(canvas, -7 * lean);
    canvas.save();
    _cloudFrame(canvas);
    final drawn = _inOut(_span(t, 150, 1250));
    if (drawn > 0) {
      final frame = Path();
      for (final m in _cloud.computeMetrics()) {
        frame.addPath(m.extractPath(0, m.length * drawn), Offset.zero);
      }
      final stroke = Paint()
        ..style = PaintingStyle.stroke
        ..strokeWidth = 7.143
        ..strokeJoin = StrokeJoin.round
        ..strokeCap = StrokeCap.round;
      final glow = .95 * _span(t, 150, 700) * (1 - _span(t, 3100, 3350));
      if (glow > 0) {
        canvas.drawPath(
          frame,
          Paint.from(stroke)
            ..color = p.introGlow.withValues(alpha: glow)
            ..maskFilter = const MaskFilter.blur(BlurStyle.normal, 3.2),
        );
      }
      canvas.drawPath(frame, stroke..color = p.navy);
    }
    canvas.restore();

    // The eyes: they pop open, blink, the right one winks, and they shut as the window opens.
    final pop = _span(t, 900, 1320);
    final open = pop == 0 ? 0.0 : _back(pop);
    final eyes = 1 - _span(t, 3200, 3380);
    if (open > 0 && eyes > 0) {
      final blink = _span(t, 1650, 1840);
      final blinkY = blink > 0 && blink < 1 ? 1 - math.sin(blink * math.pi) * .92 : 1.0;
      final wink = _out(_span(t, 2250, 2340)) * (1 - _out(_span(t, 2500, 2660)));
      final shut = _out(_span(t, 3120, 3290));
      canvas.translate(0, -12);
      canvas.scale(.95);
      for (final (cx, sy) in [(-9.5, open * blinkY * (1 - .16 * wink) * (1 - .95 * shut)), (9.5, open * blinkY * (1 - .92 * wink) * (1 - .95 * shut))]) {
        final rect = Rect.fromCenter(center: Offset(cx, 1.64), width: 11 * open.clamp(0.0, 9.0), height: 11 * math.max(0.0, sy));
        canvas.drawOval(
          rect,
          Paint()
            ..color = p.eye.withValues(alpha: eyes)
            ..maskFilter = const MaskFilter.blur(BlurStyle.normal, 1.6),
        );
        canvas.drawOval(rect, Paint()..color = p.eye.withValues(alpha: eyes));
      }
    }
    canvas.restore();
    canvas.restore();

    // A scan line sweeps down the screen at the start.
    final scan = _span(t, 0, 1600);
    if (scan > 0 && scan < 1) {
      final band = size.height * .3;
      final y = -band + (size.height + band) * _ease(scan);
      final fade = scan < .85 ? 1.0 : 1 - (scan - .85) / .15;
      final a = p.introArc;
      canvas.drawRect(
        Rect.fromLTWH(0, y, size.width, band),
        Paint()
          ..shader = ui.Gradient.linear(
            Offset(0, y),
            Offset(0, y + band),
            [a.withValues(alpha: 0), a.withValues(alpha: .06 * fade), a.withValues(alpha: .35 * fade), a.withValues(alpha: 0)],
            const [0, .7, .99, 1],
          ),
      );
    }
  }

  /// The cloud's own placement in the opening (translate(0 -12) scale(.95), then the frame's translate(-1.12 5) scale(1.12)).
  void _cloudFrame(Canvas canvas) {
    canvas.translate(0, -12);
    canvas.scale(.95);
    canvas.translate(-1.12, 5);
    canvas.scale(1.12);
  }

  /// Turns [degrees] around the opening's centre point (0, -10).
  void _turn(Canvas canvas, double degrees) {
    canvas.translate(0, -10);
    canvas.rotate(degrees * math.pi / 180);
    canvas.translate(0, 10);
  }

  @override
  bool shouldRepaint(_OpeningPainter old) => old.t != t || old.p != p;
}
