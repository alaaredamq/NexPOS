// Motion for the admin app, after the console's fx.tsx: the space background (drifting light, a slow grid, a star field that
// reaches for your finger), the cloud mark whose eyes blink and follow you, cards that rise in one after the other, numbers
// that count up, and the live clock.
//
// Two kinds of motion: one-off (a card rising, a number counting) and ambient (stars, blinking, the clock). Ambient motion never
// stops, so it is off when the phone asks for less motion and under `flutter test` (pumpAndSettle would wait for it forever).
import 'dart:async';
import 'dart:io' show Platform;
import 'dart:math' as math;

import 'package:flutter/foundation.dart';
import 'package:flutter/material.dart';
import 'package:flutter/scheduler.dart';

import '../theme.dart';

final bool _underTest = !kIsWeb && Platform.environment.containsKey('FLUTTER_TEST');

/// Whether one-off motion plays (cards rising, numbers counting). Off when the phone asks for less motion.
bool motionOn(BuildContext context) => !(MediaQuery.maybeDisableAnimationsOf(context) ?? false);

/// Whether never-ending motion plays (stars, blinking, pulsing dots, the clock's seconds).
bool ambientOn(BuildContext context) => !_underTest && motionOn(context);

/// Where a finger is on the screen right now (null when none), set by [FingerTracker] at the top of the app.
final fingertip = ValueNotifier<Offset?>(null);

/// Wraps the whole app and keeps [fingertip] up to date, without taking any touch away from the widgets below.
class FingerTracker extends StatelessWidget {
  const FingerTracker({super.key, required this.child});
  final Widget child;

  @override
  Widget build(BuildContext context) => Listener(
        behavior: HitTestBehavior.translucent,
        onPointerDown: (e) => fingertip.value = e.position,
        onPointerMove: (e) => fingertip.value = e.position,
        onPointerUp: (_) => fingertip.value = null,
        onPointerCancel: (_) => fingertip.value = null,
        child: child,
      );
}

// ---------------------------------------------------------------- the room: deep space, drifting light, a slow grid, stars

/// The background behind every page. It lives above the Navigator, so it never restarts when pages change.
class SpaceBackground extends StatefulWidget {
  const SpaceBackground({super.key});

  @override
  State<SpaceBackground> createState() => _SpaceBackgroundState();
}

class _SpaceBackgroundState extends State<SpaceBackground> with SingleTickerProviderStateMixin {
  late final Ticker _ticker = createTicker(_tick);
  final _seconds = ValueNotifier<double>(0);
  final _stars = _StarField();
  Duration _last = Duration.zero;

  void _tick(Duration elapsed) {
    // ~30 frames a second is plenty for something this slow, and kinder to the battery.
    if ((elapsed - _last).inMilliseconds < 33) return;
    final dt = math.min(3.0, (elapsed - _last).inMicroseconds / 16700);
    _last = elapsed;
    _stars.step(dt, fingertip.value);
    _seconds.value = elapsed.inMicroseconds / 1e6;
  }

  @override
  void didChangeDependencies() {
    super.didChangeDependencies();
    final on = ambientOn(context);
    if (on && !_ticker.isActive) {
      _ticker.start();
    } else if (!on && _ticker.isActive) {
      _ticker.stop();
    }
  }

  @override
  void dispose() {
    _ticker.dispose();
    _seconds.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    return RepaintBoundary(
      child: LayoutBuilder(builder: (context, box) {
        _stars.size(box.biggest);
        final vmax = math.max(box.maxWidth, box.maxHeight);
        return Stack(fit: StackFit.expand, children: [
          DecoratedBox(
            decoration: BoxDecoration(
              gradient: LinearGradient(
                begin: Alignment.topCenter,
                end: Alignment.bottomCenter,
                colors: Tokens.palette.sky,
                stops: [0, .55, 1],
              ),
            ),
          ),
          AnimatedBuilder(
            animation: _seconds,
            builder: (context, _) {
              final t = _seconds.value;
              // Each orb drifts to its far point and back (ease-in-out, alternate), at its own pace.
              double swing(double period) => 0.5 - 0.5 * math.cos(2 * math.pi * t / (period * 2));
              final a = swing(28), b = swing(34), c = swing(40);
              return Stack(fit: StackFit.expand, children: [
                _Orb(left: -0.14 * vmax + 0.18 * vmax * a, top: -0.24 * vmax + 0.10 * vmax * a, size: 0.62 * vmax * (1 + .15 * a), color: Tokens.palette.orbs[0]),
                _Orb(
                  left: box.maxWidth - 0.40 * vmax - 0.16 * vmax * b,
                  top: box.maxHeight - 0.30 * vmax - 0.12 * vmax * b,
                  size: 0.58 * vmax * (1 + .1 * b),
                  color: Tokens.palette.orbs[1],
                ),
                _Orb(left: 0.42 * box.maxWidth - 0.22 * vmax * c, top: 0.28 * box.maxHeight + 0.14 * vmax * c, size: 0.38 * vmax * (1 - .15 * c), color: Tokens.palette.orbs[2]),
                ShaderMask(
                  blendMode: BlendMode.dstIn,
                  shaderCallback: (r) => const RadialGradient(
                    center: Alignment(.1, -.3),
                    radius: .9,
                    colors: [Colors.white, Colors.transparent],
                    stops: [.2, 1],
                  ).createShader(r),
                  child: CustomPaint(painter: _GridPainter((t / 16) % 1)),
                ),
                CustomPaint(painter: _StarPainter(_stars, fingertip.value, t)),
              ]);
            },
          ),
        ]);
      }),
    );
  }
}

class _Orb extends StatelessWidget {
  const _Orb({required this.left, required this.top, required this.size, required this.color});
  final double left, top, size;
  final Color color;

  @override
  Widget build(BuildContext context) => Positioned(
        left: left,
        top: top,
        width: size,
        height: size,
        child: DecoratedBox(
          decoration: BoxDecoration(
            shape: BoxShape.circle,
            gradient: RadialGradient(colors: [color, color.withValues(alpha: 0)], stops: const [0, .62]),
          ),
        ),
      );
}

class _GridPainter extends CustomPainter {
  _GridPainter(this.shift);
  final double shift;

  @override
  void paint(Canvas canvas, Size size) {
    const cell = 56.0;
    final p = Paint()
      ..color = Tokens.palette.grid
      ..strokeWidth = 1;
    for (var x = 0.0; x <= size.width; x += cell) {
      canvas.drawLine(Offset(x, 0), Offset(x, size.height), p);
    }
    for (var y = -cell + shift * cell; y <= size.height; y += cell) {
      canvas.drawLine(Offset(0, y), Offset(size.width, y), p);
    }
  }

  @override
  bool shouldRepaint(_GridPainter old) => old.shift != shift;
}

class _Star {
  _Star(this.x, this.y, this.vx, this.vy, this.r, this.phase, this.speed, this.teal);
  double x, y;
  final double vx, vy, r, phase, speed;
  final bool teal;
}

class _StarField {
  final _rand = math.Random(7);
  final List<_Star> stars = [];
  Size _size = Size.zero;

  void size(Size s) {
    if (s == _size || s.isEmpty) return;
    _size = s;
    final n = (s.width * s.height / 19000).round().clamp(34, 95);
    while (stars.length < n) {
      stars.add(_Star(_rand.nextDouble() * s.width, _rand.nextDouble() * s.height, (_rand.nextDouble() - .5) * .14, (_rand.nextDouble() - .5) * .14,
          _rand.nextDouble() * 1.2 + .45, _rand.nextDouble() * 6.283, .5 + _rand.nextDouble() * 1.5, _rand.nextDouble() < .42));
    }
    if (stars.length > n) stars.removeRange(n, stars.length);
  }

  void step(double dt, Offset? finger) {
    const reach = 190.0;
    final w = _size.width, h = _size.height;
    for (final p in stars) {
      if (finger != null) {
        final mx = finger.dx - p.x, my = finger.dy - p.y;
        if (mx * mx + my * my < reach * reach) {
          p.x += mx * .0016 * dt;
          p.y += my * .0016 * dt;
        }
      }
      p.x += p.vx * dt;
      p.y += p.vy * dt;
      if (p.x < -20) p.x = w + 20;
      if (p.x > w + 20) p.x = -20;
      if (p.y < -20) p.y = h + 20;
      if (p.y > h + 20) p.y = -20;
    }
  }
}

class _StarPainter extends CustomPainter {
  _StarPainter(this.field, this.finger, this.t);
  final _StarField field;
  final Offset? finger;
  final double t;

  @override
  void paint(Canvas canvas, Size size) {
    const link = 135.0, reach = 190.0;
    final pal = Tokens.palette;
    Color c((int, int, int) rgb, double a) => Color.fromRGBO(rgb.$1, rgb.$2, rgb.$3, (a * pal.starK).clamp(0.0, 1.0));
    final stars = field.stars;
    final line = Paint()..strokeWidth = .6;
    for (var i = 0; i < stars.length; i++) {
      final a = stars[i];
      for (var j = i + 1; j < stars.length; j++) {
        final b = stars[j];
        final dx = a.x - b.x, dy = a.y - b.y;
        if (dx.abs() > link || dy.abs() > link) continue;
        final d = math.sqrt(dx * dx + dy * dy);
        if (d >= link) continue;
        line.color = c(pal.starLink, (1 - d / link) * .2);
        canvas.drawLine(Offset(a.x, a.y), Offset(b.x, b.y), line);
      }
      final f = finger;
      if (f != null) {
        final d = (Offset(a.x, a.y) - f).distance;
        if (d < reach) {
          line.color = c(pal.starTeal, (1 - d / reach) * .45);
          canvas.drawLine(Offset(a.x, a.y), f, line);
        }
      }
    }
    final dot = Paint();
    for (final p in stars) {
      final tw = .5 + .5 * math.sin(t * p.speed + p.phase);
      dot.color = p.teal ? c(pal.starTeal, .3 + .55 * tw) : c(pal.star, .25 + .5 * tw);
      canvas.drawCircle(Offset(p.x, p.y), p.r, dot);
    }
  }

  @override
  bool shouldRepaint(_StarPainter old) => true;
}

// ---------------------------------------------------------------- cards that rise in, one after the other

/// Plays [child] in once, [index] steps after the first: it rises, grows a touch and fades in (the console's Stagger/Item).
/// With [sideways] it slides in from the start side instead, like a row in the console's lists.
class Rise extends StatefulWidget {
  const Rise({super.key, required this.index, required this.child, this.sideways = false, this.delay = Duration.zero});
  final int index;
  final Widget child;
  final bool sideways;
  final Duration delay;

  @override
  State<Rise> createState() => _RiseState();
}

class _RiseState extends State<Rise> with SingleTickerProviderStateMixin {
  static const _length = Duration(milliseconds: 750);
  AnimationController? _c;
  late Animation<double> _v;

  @override
  void didChangeDependencies() {
    super.didChangeDependencies();
    if (_c != null || !motionOn(context)) return;
    // Only the opening plays: a card that comes into view because the list was scrolled is simply there.
    final scroll = Scrollable.maybeOf(context)?.position;
    if (scroll != null && scroll.hasPixels && scroll.pixels > 1) return;
    final step = widget.sideways ? 45 : 85;
    final wait = widget.delay.inMilliseconds + math.min(widget.index, widget.sideways ? 10 : 8) * step + (widget.sideways ? 120 : 40);
    final total = wait + _length.inMilliseconds;
    _c = AnimationController(vsync: this, duration: Duration(milliseconds: total))..forward();
    _v = CurvedAnimation(parent: _c!, curve: Interval(wait / total, 1, curve: Tokens.ease));
  }

  @override
  void dispose() {
    _c?.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    if (_c == null) return widget.child;
    return AnimatedBuilder(
      animation: _v,
      child: widget.child,
      // The same widgets wrap the child before, during and after, so nothing inside is rebuilt from scratch when it lands.
      builder: (context, child) {
        final v = _v.value;
        return Opacity(
          opacity: v.clamp(0.0, 1.0),
          child: Transform.translate(
            offset: widget.sideways ? Offset(-18 * (1 - v), 0) : Offset(0, 26 * (1 - v)),
            child: Transform.scale(scale: widget.sideways ? 1 : .985 + .015 * v, child: child),
          ),
        );
      },
    );
  }
}

// ---------------------------------------------------------------- numbers that count up

/// Counts from 0 (the first time) or from the old value (when it changes) to [value], shown through [format].
class CountUp extends StatefulWidget {
  const CountUp(this.value, {super.key, required this.format, this.style, this.delay = const Duration(milliseconds: 250)});
  final double value;
  final String Function(double) format;
  final TextStyle? style;
  final Duration delay;

  @override
  State<CountUp> createState() => _CountUpState();
}

class _CountUpState extends State<CountUp> with SingleTickerProviderStateMixin {
  late final AnimationController _c = AnimationController(vsync: this);
  Animation<double> _curve = const AlwaysStoppedAnimation(0);
  double _from = 0;
  bool _calm = false;
  bool _started = false;

  @override
  void didChangeDependencies() {
    super.didChangeDependencies();
    _calm = !motionOn(context);
    if (!_calm && !_started) _run(widget.delay);
  }

  void _run(Duration wait) {
    _started = true;
    final total = wait.inMilliseconds + 1500;
    _c.duration = Duration(milliseconds: total);
    _curve = CurvedAnimation(parent: _c, curve: Interval(wait.inMilliseconds / total, 1, curve: const _ExpoOut()));
    _c.forward(from: 0);
  }

  @override
  void didUpdateWidget(CountUp old) {
    super.didUpdateWidget(old);
    if (old.value != widget.value && !_calm) {
      _from = _shown(old.value); // carry on from what is on screen now
      _run(Duration.zero);
    }
  }

  double _shown(double target) => _from + (target - _from) * _curve.value;

  @override
  void dispose() {
    _c.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    if (_calm) return Text(widget.format(widget.value), style: widget.style);
    return AnimatedBuilder(animation: _c, builder: (context, _) => Text(widget.format(_shown(widget.value)), style: widget.style));
  }
}

class _ExpoOut extends Curve {
  const _ExpoOut();
  @override
  double transformInternal(double t) => t >= 1 ? 1 : 1 - math.pow(2, -10 * t).toDouble();
}

// ---------------------------------------------------------------- small living things

/// A glowing dot; with [blink] it fades and shrinks slowly, on and on (the console's `blip`).
class GlowDot extends StatefulWidget {
  const GlowDot({super.key, required this.color, this.size = 7, this.blink = false, this.period = const Duration(milliseconds: 2200)});
  final Color color;
  final double size;
  final bool blink;
  final Duration period;

  @override
  State<GlowDot> createState() => _GlowDotState();
}

class _GlowDotState extends State<GlowDot> with SingleTickerProviderStateMixin {
  late final AnimationController _c = AnimationController(vsync: this, duration: widget.period);

  @override
  void didChangeDependencies() {
    super.didChangeDependencies();
    if (widget.blink && ambientOn(context)) {
      _c.repeat();
    } else {
      _c.stop();
    }
  }

  @override
  void dispose() {
    _c.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final dot = Container(
      width: widget.size,
      height: widget.size,
      decoration: BoxDecoration(color: widget.color, shape: BoxShape.circle, boxShadow: [BoxShadow(color: widget.color, blurRadius: 8)]),
    );
    if (!widget.blink) return dot;
    return AnimatedBuilder(
      animation: _c,
      child: dot,
      builder: (context, child) {
        final k = .5 + .5 * math.cos(2 * math.pi * _c.value); // 1 → .. → 1
        return Opacity(opacity: .35 + .65 * k, child: Transform.scale(scale: .8 + .2 * k, child: child));
      },
    );
  }
}

/// The HUD clock: day and time, ticking every second.
class LiveClock extends StatefulWidget {
  const LiveClock({super.key, this.style});
  final TextStyle? style;

  @override
  State<LiveClock> createState() => _LiveClockState();
}

class _LiveClockState extends State<LiveClock> {
  Timer? _timer;
  DateTime _now = DateTime.now();

  @override
  void didChangeDependencies() {
    super.didChangeDependencies();
    if (ambientOn(context)) {
      _timer ??= Timer.periodic(const Duration(seconds: 1), (_) => setState(() => _now = DateTime.now()));
    }
  }

  @override
  void dispose() {
    _timer?.cancel();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    String two(int n) => n.toString().padLeft(2, '0');
    final seconds = _timer == null ? '' : ':${two(_now.second)}';
    return Text('${two(_now.hour)}:${two(_now.minute)}$seconds', style: widget.style);
  }
}

/// A light that sweeps across a loading card, again and again.
class Shimmer extends StatefulWidget {
  const Shimmer({super.key, required this.child});
  final Widget child;

  @override
  State<Shimmer> createState() => _ShimmerState();
}

class _ShimmerState extends State<Shimmer> with SingleTickerProviderStateMixin {
  late final AnimationController _c = AnimationController(vsync: this, duration: const Duration(milliseconds: 1400));

  @override
  void didChangeDependencies() {
    super.didChangeDependencies();
    if (ambientOn(context)) _c.repeat();
  }

  @override
  void dispose() {
    _c.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    return AnimatedBuilder(
      animation: _c,
      child: widget.child,
      builder: (context, child) {
        final x = 2.5 - 4 * Curves.easeInOut.transform(_c.value);
        return ShaderMask(
          blendMode: BlendMode.srcATop,
          shaderCallback: (r) => LinearGradient(
            begin: Alignment(x - 1, -.3),
            end: Alignment(x + 1, .3),
            colors: Tokens.isLight ? const [Color(0x00FFFFFF), Color(0x8CFFFFFF), Color(0x00FFFFFF)] : const [Color(0x00FFFFFF), Color(0x14FFFFFF), Color(0x00FFFFFF)],
          ).createShader(r),
          child: child,
        );
      },
    );
  }
}

// ---------------------------------------------------------------- the cloud mark, with a face that follows your finger

/// The cloud's outline in its own units (the console's CLOUD path).
Path cloudPath() => Path()
  ..moveTo(-20, 18)
  ..arcToPoint(const Offset(-20.97, -9.97), radius: const Radius.circular(14))
  ..arcToPoint(const Offset(16.43, -13.6), radius: const Radius.circular(19))
  ..arcToPoint(const Offset(20, 18), radius: const Radius.circular(16))
  ..close();

/// The logo: a blue cloud frame with two teal eyes. The eyes blink now and then, wink once in a while, look toward your finger,
/// and close while [shut] (the sign-in screen shuts them while you type the password). [draw] (0 to 1) traces the frame in, and
/// [open] (0 to 1, may overshoot) pops the eyes open; the sign-in screen animates both for its opening.
class CloudMark extends StatefulWidget {
  const CloudMark({super.key, this.size = 46, this.shut = false, this.draw = 1, this.open = 1, this.glow = true});
  final double size;
  final bool shut;
  final double draw;
  final double open;
  final bool glow;

  @override
  State<CloudMark> createState() => _CloudMarkState();
}

class _CloudMarkState extends State<CloudMark> with TickerProviderStateMixin {
  late final Ticker _ticker = createTicker(_tick);
  final _frame = ValueNotifier<int>(0);
  double _t = 0, _lookX = 0, _lookY = 0, _shut = 0;

  @override
  void initState() {
    super.initState();
    _shut = widget.shut ? 1 : 0;
  }

  @override
  void didChangeDependencies() {
    super.didChangeDependencies();
    if (ambientOn(context) && !_ticker.isActive) _ticker.start();
  }

  void _tick(Duration elapsed) {
    _t = elapsed.inMicroseconds / 1e6;
    var tx = 0.0, ty = 0.0;
    final f = fingertip.value;
    final box = context.findRenderObject() as RenderBox?;
    if (f != null && !widget.shut && box != null && box.hasSize && box.attached) {
      final c = box.localToGlobal(box.size.center(Offset.zero));
      final d = f - c;
      final len = d.distance == 0 ? 1.0 : d.distance;
      final k = math.min(1.0, len / 220);
      tx = d.dx / len * k;
      ty = d.dy / len * k;
    }
    _lookX += (tx - _lookX) * .14;
    _lookY += (ty - _lookY) * .14;
    _shut += ((widget.shut ? 1 : 0) - _shut) * .25;
    _frame.value++;
  }

  @override
  void dispose() {
    _ticker.dispose();
    _frame.dispose();
    super.dispose();
  }

  /// The console's blink keyframes (9 s): both eyes blink at 32 % and 82.5 %, the right one winks at 62–64 %.
  (double, double) _blink() {
    if (!_ticker.isActive) return (1, 1);
    final p = (_t % 9) / 9 * 100;
    double dip(double at, double half, double low) {
      final d = (p - at).abs();
      return d >= half ? 1 : low + (1 - low) * (d / half);
    }

    final both = math.min(dip(32, 2, .1), dip(82.5, 1.5, .1));
    final wink = p >= 60 && p <= 66 ? (p >= 62 && p <= 64 ? .08 : dip(p < 62 ? 62 : 64, 2, .08)) : 1.0;
    return (both, math.min(both, wink));
  }

  @override
  Widget build(BuildContext context) {
    return RepaintBoundary(
      child: SizedBox.square(
        dimension: widget.size,
        child: ValueListenableBuilder<int>(
          valueListenable: _frame,
          builder: (context, _, _) {
            final (l, r) = _blink();
            final shut = _ticker.isActive ? _shut : (widget.shut ? 1.0 : 0.0);
            return CustomPaint(
              painter: _CloudPainter(
                draw: widget.draw,
                open: widget.open,
                eyeL: l * (1 - .9 * shut),
                eyeR: r * (1 - .9 * shut),
                lookX: _lookX,
                lookY: _lookY,
                glow: widget.glow,
              ),
            );
          },
        ),
      ),
    );
  }
}

class _CloudPainter extends CustomPainter {
  _CloudPainter({required this.draw, required this.open, required this.eyeL, required this.eyeR, required this.lookX, required this.lookY, required this.glow});
  final double draw, open, eyeL, eyeR, lookX, lookY;
  final bool glow;
  static final _path = cloudPath();

  @override
  void paint(Canvas canvas, Size size) {
    // The console's viewBox (-138 -146 276 276) and its scale(3) group.
    final k = size.width / 276;
    canvas.save();
    canvas.translate(138 * k, 146 * k);
    canvas.scale(3 * k);
    // The cloud leans and turns a little with its eyes.
    canvas.translate(lookX * 2.4, lookY * 1.8);
    canvas.translate(0, 6);
    canvas.rotate(lookX * 7 * math.pi / 180);
    canvas.translate(0, -6);

    canvas.save();
    canvas.translate(-1.12, 5);
    canvas.scale(1.12);
    var frame = _path;
    if (draw < 1) {
      frame = Path();
      for (final m in _path.computeMetrics()) {
        frame.addPath(m.extractPath(0, m.length * draw.clamp(0.0, 1.0)), Offset.zero);
      }
    }
    final stroke = Paint()
      ..style = PaintingStyle.stroke
      ..strokeWidth = 7.143
      ..strokeJoin = StrokeJoin.round
      ..strokeCap = StrokeCap.round;
    if (glow) canvas.drawPath(frame, stroke..color = Tokens.navy.withAlpha(0x73)..maskFilter = const MaskFilter.blur(BlurStyle.normal, 5));
    canvas.drawPath(frame, stroke..color = Tokens.navy..maskFilter = null);
    canvas.restore();

    if (open > 0.001) {
      canvas.translate(lookX * 8, lookY * 6);
      final eye = Paint()..color = Tokens.eye;
      final halo = Paint()
        ..color = Tokens.eye.withAlpha(Tokens.isLight ? 0x4D : 0x80)
        ..maskFilter = const MaskFilter.blur(BlurStyle.normal, 3);
      for (final (cx, sy) in [(-9.5, eyeL), (9.5, eyeR)]) {
        final rect = Rect.fromCenter(center: Offset(cx, 1.64), width: 11 * open, height: 11 * open * sy.clamp(.06, 1.0));
        if (glow) canvas.drawOval(rect.inflate(1.5), halo);
        canvas.drawOval(rect, eye);
      }
    }
    canvas.restore();
  }

  @override
  bool shouldRepaint(_CloudPainter o) =>
      o.draw != draw || o.open != open || o.eyeL != eyeL || o.eyeR != eyeR || o.lookX != lookX || o.lookY != lookY || o.glow != glow;
}
