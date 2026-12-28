// The console's pieces, for a phone: glass cards whose edge lights up under your finger, the HUD strip with its live clock, the
// gradient page titles, the floating glass tab bar with a glow that springs from tab to tab, the gradient action button,
// animated bars and the loading skeleton.
import 'dart:ui' show FontFeature, ImageFilter;

import 'package:flutter/foundation.dart' show listEquals;
import 'package:flutter/material.dart';
import 'package:flutter/services.dart';

import '../theme.dart';
import 'fx.dart';

/// The console's --spring: a little overshoot.
const spring = Cubic(.34, 1.36, .64, 1);

// ---------------------------------------------------------------- glass: the one material

/// A glass panel: a faint sheen over deep blue, a hairline edge lit from the top left, and teal light on the edge where your
/// finger is (the console's `.card`). With [onTap] it presses in a little and ripples teal.
class Glass extends StatefulWidget {
  const Glass({super.key, required this.child, this.padding = const EdgeInsets.all(18), this.radius = 20, this.edge, this.onTap, this.glow});
  final Widget child;
  final EdgeInsetsGeometry padding;
  final double radius;

  /// The edge's colour at the top left (the console's `--edge`): warn for "needs you", ok for a new key.
  final Color? edge;

  /// A coloured glow around the card.
  final Color? glow;
  final VoidCallback? onTap;

  @override
  State<Glass> createState() => _GlassState();
}

class _GlassState extends State<Glass> {
  final _local = ValueNotifier<Offset?>(null);
  bool _down = false;

  @override
  void initState() {
    super.initState();
    fingertip.addListener(_finger);
  }

  @override
  void dispose() {
    fingertip.removeListener(_finger);
    _local.dispose();
    super.dispose();
  }

  void _finger() {
    if (!mounted) return;
    final box = context.findRenderObject() as RenderBox?;
    final f = fingertip.value;
    if (f == null || box == null || !box.attached || !box.hasSize) {
      _local.value = null;
      return;
    }
    final p = box.globalToLocal(f);
    _local.value = (Offset.zero & box.size).inflate(200).contains(p) ? p : null;
  }

  @override
  Widget build(BuildContext context) {
    final r = BorderRadius.circular(widget.radius);
    Widget content = Padding(padding: widget.padding, child: widget.child);
    if (widget.onTap != null) {
      content = Material(
        type: MaterialType.transparency,
        child: InkWell(
          borderRadius: r,
          onTap: widget.onTap,
          onHighlightChanged: (down) => setState(() => _down = down),
          splashColor: Tokens.accent.withAlpha(0x22),
          highlightColor: Tokens.navy.withAlpha(0x10),
          child: content,
        ),
      );
    }
    final panel = CustomPaint(
      painter: OuterShadow(widget.radius, [
        BoxShadow(color: Tokens.shade(0x59), blurRadius: 40, offset: Offset(0, 20), spreadRadius: -22),
        if (widget.glow != null) BoxShadow(color: widget.glow!.withValues(alpha: .35), blurRadius: 36, spreadRadius: -14),
      ]),
      foregroundPainter: _EdgePainter(_local, widget.radius, widget.edge),
      child: DecoratedBox(
        decoration: BoxDecoration(
          borderRadius: r,
          gradient: LinearGradient(begin: Alignment.topCenter, end: Alignment.bottomCenter, colors: [Tokens.glassTop, Tokens.glassBottom]),
        ),
        child: content,
      ),
    );
    if (widget.onTap == null) return panel;
    return AnimatedScale(scale: _down ? .975 : 1, duration: const Duration(milliseconds: 260), curve: _down ? Tokens.ease : spring, child: panel);
  }
}

/// Shadows drawn only outside a rounded box, as CSS does. Flutter's BoxShadow also paints under the box, which shows through
/// see-through glass as a dark shape inside the card.
class OuterShadow extends CustomPainter {
  const OuterShadow(this.radius, this.shadows);
  final double radius;
  final List<BoxShadow> shadows;

  @override
  void paint(Canvas canvas, Size size) {
    if (shadows.isEmpty) return;
    final rr = RRect.fromRectAndRadius(Offset.zero & size, Radius.circular(radius));
    canvas.save();
    canvas.clipPath(Path()
      ..fillType = PathFillType.evenOdd
      ..addRect((Offset.zero & size).inflate(160))
      ..addRRect(rr));
    for (final s in shadows) {
      canvas.drawRRect(rr.shift(s.offset).inflate(s.spreadRadius), s.toPaint());
    }
    canvas.restore();
  }

  @override
  bool shouldRepaint(OuterShadow old) => old.radius != radius || !listEquals(old.shadows, shadows);
}

class _EdgePainter extends CustomPainter {
  _EdgePainter(this.local, this.radius, this.edge) : super(repaint: local);
  final ValueNotifier<Offset?> local;
  final double radius;
  final Color? edge;

  @override
  void paint(Canvas canvas, Size size) {
    final rect = Offset.zero & size;
    final rr = RRect.fromRectAndRadius(rect.deflate(.5), Radius.circular(radius));
    final stroke = Paint()
      ..style = PaintingStyle.stroke
      ..strokeWidth = 1
      ..shader = LinearGradient(
        begin: Alignment.topLeft,
        end: Alignment.bottomRight,
        colors: [edge?.withValues(alpha: .55) ?? Tokens.palette.edgeTop, Tokens.palette.edgeMid, Tokens.palette.edgeEnd],
        stops: const [0, .38, 1],
      ).createShader(rect);
    canvas.drawRRect(rr, stroke);
    final p = local.value;
    if (p == null) return;
    // The card's face brightens a little around the finger, and its edge burns teal there.
    canvas.save();
    canvas.clipRRect(rr);
    canvas.drawRect(rect, Paint()..shader = RadialGradient(colors: [Tokens.navy.withAlpha(0x18), Tokens.navy.withAlpha(0x00)]).createShader(Rect.fromCircle(center: p, radius: 300)));
    canvas.restore();
    canvas.drawRRect(
      rr,
      Paint()
        ..style = PaintingStyle.stroke
        ..strokeWidth = 1.4
        ..shader = RadialGradient(colors: [Tokens.accent.withAlpha(0xD9), Tokens.accent.withAlpha(0x00)]).createShader(Rect.fromCircle(center: p, radius: 170)),
    );
  }

  @override
  bool shouldRepaint(_EdgePainter old) => old.edge != edge || old.radius != radius || old.local != local;
}

/// A card heading in the console's voice: small mono capitals after a glowing teal square, or after [icon].
class CardHeading extends StatelessWidget {
  const CardHeading(this.text, {super.key, this.icon, this.color});
  final String text;
  final IconData? icon;
  final Color? color;

  @override
  Widget build(BuildContext context) {
    return Row(mainAxisSize: MainAxisSize.min, children: [
      if (icon != null)
        Icon(icon, size: 17, color: Tokens.accent, shadows: [Shadow(color: Tokens.accent.withAlpha(0xB3), blurRadius: 8)])
      else
        Container(
          width: 6,
          height: 6,
          decoration: BoxDecoration(color: Tokens.accent, borderRadius: BorderRadius.circular(2), boxShadow: [BoxShadow(color: Tokens.accent, blurRadius: 10)]),
        ),
      const SizedBox(width: 10),
      Flexible(child: Text(text.toUpperCase(), style: monoCaps(color: color), overflow: TextOverflow.ellipsis)),
    ]);
  }
}

// ---------------------------------------------------------------- the top of a section: HUD strip and a gradient title

/// Text painted with the console's white-to-blue-to-teal heading gradient.
class GradientText extends StatelessWidget {
  const GradientText(this.text, {super.key, required this.style, this.maxLines = 1});
  final String text;
  final TextStyle style;
  final int maxLines;

  @override
  Widget build(BuildContext context) => ShaderMask(
        blendMode: BlendMode.srcIn,
        shaderCallback: (r) => Tokens.gradText.createShader(r),
        child: Text(text, style: style.copyWith(color: Colors.white), maxLines: maxLines, overflow: TextOverflow.ellipsis),
      );
}

/// "● PROVIDER CONSOLE ———— 14:32:07": the console's HUD line. Where buttons beside the title leave little room, the clock goes.
class Hud extends StatelessWidget {
  const Hud({super.key});

  @override
  Widget build(BuildContext context) {
    return LayoutBuilder(
      builder: (context, room) => Row(children: [
        GlowDot(color: Tokens.accent, blink: true),
        const SizedBox(width: 8),
        ConstrainedBox(
          constraints: BoxConstraints(maxWidth: (room.maxWidth - 40).clamp(0, double.infinity)),
          child: Text('PROVIDER CONSOLE', maxLines: 1, overflow: TextOverflow.ellipsis, style: monoCaps(size: 10.5, color: Tokens.accent, spacing: 1.7)),
        ),
        const SizedBox(width: 12),
        Expanded(
          child: Container(
            height: 1,
            decoration: BoxDecoration(gradient: LinearGradient(colors: [Tokens.lineBase.withAlpha(0x40), Tokens.lineBase.withAlpha(0x00)])),
          ),
        ),
        if (room.maxWidth >= MediaQuery.textScalerOf(context).scale(260)) ...[
          const SizedBox(width: 12),
          LiveClock(style: monoCaps(size: 10.5, spacing: 1.2).copyWith(fontFeatures: const [FontFeature.tabularFigures()])),
        ],
      ]),
    );
  }
}

/// The app bar of a main section: the HUD line over a big gradient title.
class ConsoleAppBar extends StatelessWidget implements PreferredSizeWidget {
  const ConsoleAppBar({super.key, required this.title, this.actions});
  final String title;
  final List<Widget>? actions;

  @override
  Size get preferredSize => const Size.fromHeight(98);

  @override
  Widget build(BuildContext context) {
    return AppBar(
      toolbarHeight: 98,
      titleSpacing: 20,
      title: Column(crossAxisAlignment: CrossAxisAlignment.start, mainAxisSize: MainAxisSize.min, children: [
        const Hud(),
        const SizedBox(height: 12),
        Rise(index: 0, sideways: true, child: GradientText(title, style: const TextStyle(fontSize: 31, fontWeight: FontWeight.w600, letterSpacing: -1.1, height: 1.1))),
      ]),
      actions: actions == null ? null : [...actions!, const SizedBox(width: 8)],
    );
  }
}

// ---------------------------------------------------------------- the floating glass tab bar

class ConsoleNavItem {
  const ConsoleNavItem(this.icon, this.label);
  final IconData icon;
  final String label;
}

/// The console's rail, laid along the bottom: glass, with one glowing highlight that springs to the tab you pick, and the "Add"
/// button in the middle.
class ConsoleNavBar extends StatelessWidget {
  const ConsoleNavBar({super.key, required this.selected, required this.onSelect, required this.items, required this.onAdd, this.badges = const {}});
  final int selected;
  final ValueChanged<int> onSelect;
  final List<ConsoleNavItem> items;
  final VoidCallback onAdd;

  /// A number on a tab's icon, by the tab's place.
  final Map<int, int> badges;

  /// The Add button's slot, in the middle of the tabs.
  int get _add => items.length ~/ 2;
  int _slotOf(int tab) => tab < _add ? tab : tab + 1;

  @override
  Widget build(BuildContext context) {
    final calm = !motionOn(context);
    return SafeArea(
      top: false,
      minimum: const EdgeInsets.fromLTRB(12, 0, 12, 10),
      child: CustomPaint(
        painter: OuterShadow(24, [BoxShadow(color: Tokens.shade(0x99), blurRadius: 40, offset: Offset(0, 16), spreadRadius: -16)]),
        child: ClipRRect(
          borderRadius: BorderRadius.circular(24),
          child: BackdropFilter(
            filter: ImageFilter.blur(sigmaX: 18, sigmaY: 18),
            child: DecoratedBox(
              decoration: BoxDecoration(
                borderRadius: BorderRadius.circular(24),
                border: Border.all(color: Tokens.line),
                gradient: LinearGradient(
                  begin: Alignment.topCenter,
                  end: Alignment.bottomCenter,
                  colors: [Tokens.palette.barTop, Tokens.palette.barBottom],
                ),
              ),
              child: SizedBox(
                height: 66,
                child: LayoutBuilder(builder: (context, box) {
                  final slot = box.maxWidth / (items.length + 1);
                  return Stack(children: [
                    AnimatedPositioned(
                      duration: calm ? Duration.zero : const Duration(milliseconds: 520),
                      curve: spring,
                      left: slot * _slotOf(selected) + 5,
                      top: 6,
                      width: slot - 10,
                      height: 54,
                      child: const _NavGlow(),
                    ),
                    Row(children: [
                      for (var i = 0; i < items.length; i++) ...[
                        if (i == _add) Expanded(child: Center(child: _AddButton(onTap: onAdd))),
                        Expanded(child: _NavButton(item: items[i], selected: i == selected, badge: badges[i] ?? 0, onTap: () => onSelect(i))),
                      ],
                    ]),
                  ]);
                }),
              ),
            ),
          ),
        ),
      ),
    );
  }
}

class _NavGlow extends StatelessWidget {
  const _NavGlow();

  @override
  Widget build(BuildContext context) {
    return Stack(clipBehavior: Clip.none, children: [
      Positioned.fill(
        child: CustomPaint(
          painter: OuterShadow(16, [BoxShadow(color: Tokens.navy.withAlpha(0x80), blurRadius: 26, spreadRadius: -8)]),
          child: DecoratedBox(
            decoration: BoxDecoration(
              borderRadius: BorderRadius.circular(16),
              border: Border.all(color: Tokens.lineBase.withAlpha(0x42)),
              gradient: LinearGradient(begin: Alignment.topCenter, end: Alignment.bottomCenter, colors: [Tokens.navy.withAlpha(0x3D), Tokens.accent.withAlpha(0x0F)]),
            ),
          ),
        ),
      ),
      // The teal bar on the lit tab (the console draws it on the rail's edge).
      Positioned(
        top: -1,
        left: 0,
        right: 0,
        child: Center(
          child: Container(
            width: 24,
            height: 3,
            decoration: BoxDecoration(
              color: Tokens.accent,
              borderRadius: BorderRadius.circular(3),
              boxShadow: [BoxShadow(color: Tokens.accent, blurRadius: 12), BoxShadow(color: Tokens.accent, blurRadius: 3)],
            ),
          ),
        ),
      ),
    ]);
  }
}

/// "+": the one place to add anything (a client, a payment, an expense, a key), whatever tab is open.
class _AddButton extends StatelessWidget {
  const _AddButton({required this.onTap});
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) {
    final r = BorderRadius.circular(17);
    return Tooltip(
      message: 'Add',
      child: Container(
        width: 50,
        height: 50,
        decoration: BoxDecoration(
          gradient: Tokens.grad,
          borderRadius: r,
          boxShadow: [BoxShadow(color: Tokens.palette.gradGlow.withAlpha(0x99), blurRadius: 20, offset: const Offset(0, 6), spreadRadius: -6)],
        ),
        child: Material(
          type: MaterialType.transparency,
          child: InkWell(
            borderRadius: r,
            splashColor: const Color(0x40FFFFFF),
            onTap: () {
              HapticFeedback.selectionClick();
              onTap();
            },
            child: Icon(Icons.add, color: Tokens.onGrad, size: 27, semanticLabel: 'Add'),
          ),
        ),
      ),
    );
  }
}

class _NavButton extends StatelessWidget {
  const _NavButton({required this.item, required this.selected, required this.onTap, this.badge = 0});
  final ConsoleNavItem item;
  final bool selected;
  final VoidCallback onTap;
  final int badge;

  @override
  Widget build(BuildContext context) {
    return Semantics(
      button: true,
      selected: selected,
      child: GestureDetector(
        behavior: HitTestBehavior.opaque,
        onTap: () {
          HapticFeedback.selectionClick();
          onTap();
        },
        child: Column(mainAxisAlignment: MainAxisAlignment.center, children: [
          Badge.count(
            count: badge,
            isLabelVisible: badge > 0,
            backgroundColor: Tokens.accent,
            textColor: Tokens.onGrad,
            child: AnimatedScale(
              scale: selected ? 1.14 : 1,
              duration: const Duration(milliseconds: 420),
              curve: spring,
              child: AnimatedSwitcher(
                duration: const Duration(milliseconds: 250),
                child: Icon(
                  item.icon,
                  key: ValueKey(selected),
                  size: 23,
                  color: selected ? Tokens.accent : Tokens.rail,
                  shadows: selected ? [Shadow(color: Tokens.accent.withAlpha(0xCC), blurRadius: 10)] : null,
                ),
              ),
            ),
          ),
          const SizedBox(height: 4),
          AnimatedDefaultTextStyle(
            duration: const Duration(milliseconds: 250),
            style: TextStyle(fontFamily: Tokens.sans, fontSize: 11.5, fontWeight: selected ? FontWeight.w600 : FontWeight.w500, color: selected ? Tokens.hi : Tokens.rail, letterSpacing: .1),
            child: Text(item.label, maxLines: 1, overflow: TextOverflow.fade, softWrap: false),
          ),
        ]),
      ),
    );
  }
}

// ---------------------------------------------------------------- the gradient action button

/// The page's main action, floating bottom right: the blue-to-teal gradient, glowing, popping in with a spring.
class GlowFab extends StatelessWidget {
  const GlowFab({super.key, required this.label, required this.icon, required this.onPressed});
  final String label;
  final IconData icon;
  final VoidCallback onPressed;

  @override
  Widget build(BuildContext context) {
    final r = BorderRadius.circular(18);
    return TweenAnimationBuilder<double>(
      tween: Tween(begin: 0, end: 1),
      duration: motionOn(context) ? const Duration(milliseconds: 800) : Duration.zero,
      curve: const Interval(.25, 1, curve: Cubic(.34, 1.5, .64, 1)),
      builder: (context, v, child) => Opacity(opacity: v.clamp(0.0, 1.0), child: Transform.scale(scale: .55 + .45 * v, child: child)),
      child: Container(
        decoration: BoxDecoration(
          gradient: Tokens.grad,
          borderRadius: r,
          boxShadow: [
            BoxShadow(color: Tokens.palette.gradGlow.withAlpha(0xA6), blurRadius: 30, offset: Offset(0, 12), spreadRadius: -10),
            BoxShadow(color: Tokens.navy.withAlpha(0x40), blurRadius: 40, spreadRadius: -6),
          ],
        ),
        foregroundDecoration: BoxDecoration(
          borderRadius: r,
          gradient: const LinearGradient(begin: Alignment.topCenter, end: Alignment.bottomCenter, colors: [Color(0x47FFFFFF), Color(0x00FFFFFF)], stops: [0, .55]),
        ),
        child: Material(
          type: MaterialType.transparency,
          child: InkWell(
            borderRadius: r,
            onTap: onPressed,
            splashColor: const Color(0x40FFFFFF),
            child: Padding(
              padding: const EdgeInsets.fromLTRB(18, 15, 22, 15),
              child: Row(mainAxisSize: MainAxisSize.min, children: [
                Icon(icon, color: Tokens.onGrad, size: 21),
                const SizedBox(width: 8),
                Text(label, style: TextStyle(color: Tokens.onGrad, fontSize: 15, fontWeight: FontWeight.w600)),
              ]),
            ),
          ),
        ),
      ),
    );
  }
}

// ---------------------------------------------------------------- bars that fill

/// A rounded bar that fills to [value] (0 to 1) when it first shows, and glides when the value changes.
class GlowBar extends StatelessWidget {
  const GlowBar({super.key, required this.value, this.color, this.height = 8, this.delay = 0});
  final double value;
  final Color? color;
  final double height;

  /// 0 to 1 of the fill's time spent waiting, so bars in a list fill one after the other.
  final double delay;

  @override
  Widget build(BuildContext context) {
    final color = this.color ?? Tokens.data;
    final v = value.isNaN ? 0.0 : value.clamp(0.0, 1.0);
    return Semantics(
      value: '${(v * 100).round()}%',
      child: Container(
        height: height,
        decoration: BoxDecoration(color: Tokens.noneBg, borderRadius: BorderRadius.circular(99), border: Border.all(color: Tokens.line2)),
        child: TweenAnimationBuilder<double>(
          tween: Tween(begin: 0, end: v),
          duration: motionOn(context) ? const Duration(milliseconds: 1200) : Duration.zero,
          curve: Interval(delay.clamp(0.0, .6), 1, curve: Tokens.ease),
          builder: (context, f, _) => FractionallySizedBox(
            alignment: AlignmentDirectional.centerStart,
            widthFactor: f,
            child: DecoratedBox(
              decoration: BoxDecoration(
                borderRadius: BorderRadius.circular(99),
                gradient: LinearGradient(colors: [color.withValues(alpha: .65), color]),
                boxShadow: [BoxShadow(color: color.withValues(alpha: .55), blurRadius: 10, spreadRadius: -2)],
              ),
            ),
          ),
        ),
      ),
    );
  }
}

// ---------------------------------------------------------------- loading

/// Glass cards with a light sweeping over them, while a page loads.
class SkeletonPage extends StatelessWidget {
  const SkeletonPage({super.key});

  @override
  Widget build(BuildContext context) {
    Widget bar(double w, {double h = 10}) => Container(
          width: w,
          height: h,
          decoration: BoxDecoration(color: Tokens.fg.withAlpha(Tokens.isLight ? 0x10 : 0x14), borderRadius: BorderRadius.circular(6)),
        );
    Widget card(double height, List<Widget> lines) => Glass(
          child: SizedBox(
            height: height,
            child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
              for (final l in lines) ...[l, const SizedBox(height: 12)],
            ]),
          ),
        );
    return Semantics(
      label: 'Loading',
      child: Shimmer(
        child: ListView(
          physics: const NeverScrollableScrollPhysics(),
          padding: const EdgeInsets.fromLTRB(16, 8, 16, 16),
          children: [
            card(64, [bar(140), bar(220, h: 8)]),
            const SizedBox(height: 14),
            Row(children: [
              Expanded(child: card(62, [bar(70, h: 8), bar(96, h: 18)])),
              const SizedBox(width: 12),
              Expanded(child: card(62, [bar(70, h: 8), bar(96, h: 18)])),
            ]),
            const SizedBox(height: 14),
            card(120, [bar(110, h: 8), bar(240), bar(200), bar(160)]),
            const SizedBox(height: 14),
            card(90, [bar(130, h: 8), bar(260, h: 26)]),
          ],
        ),
      ),
    );
  }
}
