// Changing between light and dark, as the console does: the new theme spreads out in a circle from the button you pressed.
//
// The colours are read from [Tokens] when widgets build and paint, so a change swaps the palette, rebuilds every widget and
// repaints everything. A picture of the old screen is laid on top first and a growing hole is cut through it, so you see the
// new theme spread out rather than jump.
import 'dart:math' as math;
import 'dart:ui' as ui;

import 'package:flutter/material.dart';
import 'package:flutter/rendering.dart';
import 'package:flutter/services.dart';
import 'package:provider/provider.dart';

import '../state/appearance.dart';
import '../theme.dart';
import 'console.dart' show spring;
import 'fx.dart';

/// Wraps the whole app (inside MaterialApp.builder) and carries out every theme change [appearance] asks for.
class ThemeSwitcher extends StatefulWidget {
  const ThemeSwitcher({super.key, required this.appearance, required this.child});
  final Appearance appearance;
  final Widget child;

  @override
  State<ThemeSwitcher> createState() => _ThemeSwitcherState();
}

class _ThemeSwitcherState extends State<ThemeSwitcher> with SingleTickerProviderStateMixin {
  final _shot = GlobalKey();
  late final AnimationController _wipe = AnimationController(vsync: this, duration: const Duration(milliseconds: 720));
  ui.Image? _old;
  Offset? _from;

  @override
  void initState() {
    super.initState();
    widget.appearance.addListener(_changed);
  }

  @override
  void didUpdateWidget(ThemeSwitcher old) {
    super.didUpdateWidget(old);
    if (old.appearance != widget.appearance) {
      old.appearance.removeListener(_changed);
      widget.appearance.addListener(_changed);
    }
  }

  @override
  void dispose() {
    widget.appearance.removeListener(_changed);
    _wipe.dispose();
    _old?.dispose();
    super.dispose();
  }

  void _changed() {
    final light = widget.appearance.light;
    if (light == Tokens.isLight || !mounted) return;
    ui.Image? before;
    if (ambientOn(context)) {
      try {
        final box = _shot.currentContext?.findRenderObject() as RenderRepaintBoundary?;
        before = box?.toImageSync(pixelRatio: MediaQuery.devicePixelRatioOf(context));
      } catch (_) {
        before = null; // no picture: the theme simply changes
      }
    }
    Tokens.use(light ? Palette.light : Palette.dark);
    _refreshEverything();
    _old?.dispose();
    setState(() {
      _old = before;
      _from = widget.appearance.origin;
    });
    if (before != null) {
      _wipe.forward(from: 0).whenCompleteOrCancel(() {
        if (!mounted) return;
        setState(() {
          _old?.dispose();
          _old = null;
        });
      });
    }
  }

  /// Every widget builds again and everything paints again, so all of them read the new colours.
  void _refreshEverything() {
    void build(Element e) {
      e.markNeedsBuild();
      e.visitChildren(build);
    }

    void paint(RenderObject r) {
      r.markNeedsPaint();
      r.visitChildren(paint);
    }

    WidgetsBinding.instance.rootElement?.visitChildren(build);
    for (final view in RendererBinding.instance.renderViews) {
      paint(view);
    }
  }

  @override
  Widget build(BuildContext context) {
    return AnnotatedRegion<SystemUiOverlayStyle>(
      value: systemBars(),
      child: Stack(
        fit: StackFit.expand,
        children: [
          RepaintBoundary(key: _shot, child: widget.child),
          if (_old != null)
            Positioned.fill(
              child: IgnorePointer(
                child: AnimatedBuilder(
                  animation: _wipe,
                  builder: (context, _) => CustomPaint(painter: _WipePainter(_old!, _from, Curves.easeInOutCubic.transform(_wipe.value))),
                ),
              ),
            ),
        ],
      ),
    );
  }
}

/// The old screen with a circle cut out of it that grows from [from] until nothing of the old screen is left.
class _WipePainter extends CustomPainter {
  _WipePainter(this.image, this.from, this.t);
  final ui.Image image;
  final Offset? from;
  final double t;

  @override
  void paint(Canvas canvas, Size size) {
    final o = from ?? size.center(Offset.zero);
    final far = [Offset.zero, Offset(size.width, 0), Offset(0, size.height), Offset(size.width, size.height)].map((c) => (c - o).distance).reduce(math.max);
    final r = far * t;
    canvas.save();
    canvas.clipPath(
      Path()
        ..fillType = PathFillType.evenOdd
        ..addRect(Offset.zero & size)
        ..addOval(Rect.fromCircle(center: o, radius: r)),
    );
    paintImage(canvas: canvas, rect: Offset.zero & size, image: image, fit: BoxFit.fill, filterQuality: FilterQuality.medium);
    canvas.restore();
    // A thin teal ring rides the edge of the circle.
    if (t > 0 && t < 1) {
      canvas.drawCircle(
        o,
        r,
        Paint()
          ..style = PaintingStyle.stroke
          ..strokeWidth = 2
          ..color = Tokens.accent.withValues(alpha: .6 * (1 - t))
          ..maskFilter = const MaskFilter.blur(BlurStyle.normal, 2),
      );
    }
  }

  @override
  bool shouldRepaint(_WipePainter old) => old.t != t || old.image != image || old.from != from;
}

/// The console's light/dark button: a sun at night (tap for day), a moon by day; they turn and swap. The new theme spreads out
/// from the button.
class ThemeToggle extends StatelessWidget {
  const ThemeToggle({super.key, this.size = 44});
  final double size;

  @override
  Widget build(BuildContext context) {
    final light = Tokens.isLight;
    final calm = !motionOn(context);
    Widget icon(IconData data, bool shown, double turn) => AnimatedRotation(
      turns: shown ? 0 : turn,
      duration: calm ? Duration.zero : const Duration(milliseconds: 500),
      curve: spring,
      child: AnimatedScale(
        scale: shown ? 1 : .4,
        duration: calm ? Duration.zero : const Duration(milliseconds: 500),
        curve: spring,
        child: AnimatedOpacity(
          opacity: shown ? 1 : 0,
          duration: calm ? Duration.zero : const Duration(milliseconds: 300),
          child: Icon(data, size: 21, color: Tokens.ink2),
        ),
      ),
    );
    return Semantics(
      button: true,
      label: light ? 'Switch to dark mode' : 'Switch to light mode',
      child: Tooltip(
        message: 'Light or dark',
        child: Material(
          type: MaterialType.transparency,
          child: InkWell(
            customBorder: RoundedRectangleBorder(borderRadius: BorderRadius.circular(13)),
            onTap: () {
              HapticFeedback.selectionClick();
              final box = context.findRenderObject() as RenderBox?;
              final centre = box?.localToGlobal(box.size.center(Offset.zero));
              context.read<Appearance>().toggle(from: centre);
            },
            child: Ink(
              width: size,
              height: size,
              decoration: BoxDecoration(
                borderRadius: BorderRadius.circular(13),
                color: Tokens.isLight ? const Color(0xB3FFFFFF) : Tokens.fg.withAlpha(0x0D),
                border: Border.all(color: Tokens.line),
              ),
              child: Stack(alignment: Alignment.center, children: [icon(Icons.light_mode_outlined, !light, .25), icon(Icons.dark_mode_outlined, light, -.25)]),
            ),
          ),
        ),
      ),
    );
  }
}
