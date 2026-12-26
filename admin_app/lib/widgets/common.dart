import 'dart:ui' show FontFeature, ImageFilter;

import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:provider/provider.dart';
import 'package:url_launcher/url_launcher.dart';

import '../api/admin_api.dart';
import '../api/models.dart';
import '../state/session.dart';
import '../theme.dart';
import '../util/format.dart';
import 'console.dart';
import 'fx.dart';

enum Tone { ok, warn, bad, none, info }

(Color, Color) toneColors(Tone tone) => switch (tone) {
      Tone.ok => (Tokens.ok, Tokens.okBg),
      Tone.warn => (Tokens.warn, Tokens.warnBg),
      Tone.bad => (Tokens.bad, Tokens.badBg),
      Tone.info => (Tokens.navy, Tokens.navyLight),
      Tone.none => (Tokens.none, Tokens.noneBg),
    };

/// The same words and colours as the portal (Pills.Plan).
(Tone, String) planPill(PlanState state) => switch (state) {
      PlanState.active => (Tone.ok, 'Active'),
      PlanState.grace => (Tone.warn, 'Grace week'),
      PlanState.expired => (Tone.bad, 'Expired'),
      PlanState.suspended => (Tone.bad, 'Suspended'),
      PlanState.none => (Tone.none, 'No plan'),
    };

/// Pills.Health in the portal.
(Tone, String) healthPill(String health) => switch (health) {
      'Ok' => (Tone.ok, 'In contact'),
      'Stale' => (Tone.warn, 'Quiet'),
      'Down' => (Tone.bad, 'No contact'),
      _ => (Tone.none, 'Never connected'),
    };

Tone connectionTone(String connection) => switch (connection) {
      'Connected' => Tone.ok,
      'WaitingForShop' => Tone.info,
      'LinkExpired' || 'Disconnected' => Tone.warn,
      _ => Tone.none,
    };

/// LicenseRules.Pill in the portal.
Tone licenceTone(String status) => switch (status) {
      'Active' || 'Updates' => Tone.ok,
      'EndingSoon' || 'UpdatesEnding' => Tone.warn,
      'Grace' || 'Expired' => Tone.bad,
      _ => Tone.none,
    };

class Pill extends StatelessWidget {
  const Pill(this.text, {super.key, this.tone = Tone.none, this.dot = false});

  final String text;
  final Tone tone;
  final bool dot;

  @override
  Widget build(BuildContext context) {
    final (fg, bg) = toneColors(tone);
    return Container(
      padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 3),
      decoration: BoxDecoration(color: bg, borderRadius: BorderRadius.circular(99), border: Border.all(color: fg.withValues(alpha: .28))),
      child: Row(mainAxisSize: MainAxisSize.min, children: [
        // The console's pills glow from a dot; a healthy one breathes.
        if (dot) ...[GlowDot(color: fg, size: 6, blink: tone == Tone.ok, period: const Duration(milliseconds: 2400)), const SizedBox(width: 7)],
        Text(text, style: TextStyle(color: fg, fontSize: 12.5, fontWeight: FontWeight.w500, height: 1.4)),
      ]),
    );
  }
}

/// A white card with a heading, the building block of every detail page.
class SectionCard extends StatelessWidget {
  const SectionCard({super.key, this.title, this.trailing, required this.children, this.padding = const EdgeInsets.all(18), this.edge, this.icon});

  final String? title;
  final Widget? trailing;
  final List<Widget> children;
  final EdgeInsets padding;

  /// Lights the card's edge and heading in a colour (warn for "needs you").
  final Color? edge;
  final IconData? icon;

  @override
  Widget build(BuildContext context) {
    return Glass(
      padding: padding,
      edge: edge,
      child: Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
        if (title != null || trailing != null)
          Padding(
            padding: const EdgeInsets.only(bottom: 12),
            child: ConstrainedBox(
              constraints: const BoxConstraints(minHeight: 28),
              child: Row(children: [
                if (title != null)
                  Expanded(child: Align(alignment: AlignmentDirectional.centerStart, child: CardHeading(title!, icon: icon, color: edge ?? Tokens.ink2))),
                ?trailing,
              ]),
            ),
          ),
        ...children,
      ]),
    );
  }
}

/// "Label ........ value" on one line; the value wraps under it when long.
class InfoRow extends StatelessWidget {
  const InfoRow(this.label, this.value, {super.key, this.mono = false});

  final String label;
  final String value;
  final bool mono;

  @override
  Widget build(BuildContext context) {
    return Padding(
      padding: const EdgeInsets.symmetric(vertical: 5),
      child: Row(crossAxisAlignment: CrossAxisAlignment.start, children: [
        SizedBox(width: 120, child: Text(label, style: TextStyle(color: Tokens.muted, fontSize: 14))),
        Expanded(
          child: SelectableText(value.isEmpty ? '—' : value,
              style: TextStyle(fontSize: 14, color: Tokens.ink, fontFamily: mono ? Tokens.mono : null, fontFamilyFallback: mono ? Tokens.monoFallback : null, fontWeight: FontWeight.w500)),
        ),
      ]),
    );
  }
}

/// A page's title over the client it belongs to.
class PageTitle extends StatelessWidget {
  const PageTitle(this.title, this.client, {super.key});
  final String title;
  final String? client;

  @override
  Widget build(BuildContext context) => Column(crossAxisAlignment: CrossAxisAlignment.start, mainAxisSize: MainAxisSize.min, children: [
        Text(title, overflow: TextOverflow.ellipsis),
        if (client?.isNotEmpty == true)
          Text(client!, overflow: TextOverflow.ellipsis, style: TextStyle(color: Tokens.muted, fontSize: 13, fontWeight: FontWeight.w500, letterSpacing: 0)),
      ]);
}

/// Text a person typed, in the direction of its own language (Arabic reads from the right).
class PlainText extends StatelessWidget {
  const PlainText(this.text, {super.key, this.style, this.maxLines});
  final String text;
  final TextStyle? style;
  final int? maxLines;

  @override
  Widget build(BuildContext context) => Text(text,
      style: style,
      maxLines: maxLines,
      overflow: maxLines == null ? null : TextOverflow.ellipsis,
      textDirection: isRtl(text) ? TextDirection.rtl : TextDirection.ltr);
}

class MutedText extends StatelessWidget {
  const MutedText(this.text, {super.key, this.size = 14});
  final String text;
  final double size;

  @override
  Widget build(BuildContext context) => Text(text, style: TextStyle(color: Tokens.muted, fontSize: size, height: 1.35));
}

class EmptyState extends StatelessWidget {
  const EmptyState({super.key, required this.icon, required this.title, this.message, this.action});

  final IconData icon;
  final String title;
  final String? message;
  final Widget? action;

  @override
  Widget build(BuildContext context) {
    return Padding(
      padding: const EdgeInsets.symmetric(horizontal: 32, vertical: 48),
      child: Column(children: [
        Container(
          width: 76,
          height: 76,
          decoration: BoxDecoration(
            shape: BoxShape.circle,
            color: Tokens.navyLight,
            border: Border.all(color: Tokens.line),
            boxShadow: [BoxShadow(color: Tokens.navy.withAlpha(0x40), blurRadius: 30, spreadRadius: -6)],
          ),
          child: Icon(icon, size: 34, color: Tokens.accent, shadows: [Shadow(color: Tokens.accent.withAlpha(0x99), blurRadius: 12)]),
        ),
        const SizedBox(height: 16),
        Text(title, textAlign: TextAlign.center, style: TextStyle(fontSize: 19, fontWeight: FontWeight.w600, color: Tokens.hi)),
        if (message != null) ...[const SizedBox(height: 6), Text(message!, textAlign: TextAlign.center, style: TextStyle(color: Tokens.muted))],
        if (action != null) ...[const SizedBox(height: 16), action!],
      ]),
    );
  }
}

/// Loads something from the cloud and shows it, with a spinner first, the error and a retry when it fails, and pull-to-refresh.
/// [builder] gets a reload function to call after a change.
class Loader<T> extends StatefulWidget {
  const Loader({super.key, required this.load, required this.builder});

  final Future<T> Function(AdminApi api) load;
  final Widget Function(BuildContext context, T data, Future<void> Function() reload) builder;

  @override
  State<Loader<T>> createState() => LoaderState<T>();
}

class LoaderState<T> extends State<Loader<T>> {
  T? _data;
  Object? _error;
  bool _loading = true;
  late final ValueNotifier<int> _version;

  /// A load is on its way; [_again] asks for one more after it, so a change made meanwhile is not missed.
  Future<void>? _running;
  bool _again = false;

  @override
  void initState() {
    super.initState();
    // Any change made from the app (here or on another page or tab) reloads what this screen shows, without a spinner.
    _version = context.read<Session>().dataVersion..addListener(_changed);
    reload();
  }

  @override
  void dispose() {
    _version.removeListener(_changed);
    super.dispose();
  }

  void _changed() {
    if (mounted) reload();
  }

  Future<void> reload() async {
    if (_running != null) {
      _again = true;
      return _running;
    }
    _running = _load();
    try {
      await _running;
    } finally {
      _running = null;
    }
    if (_again && mounted) {
      _again = false;
      await reload();
    }
  }

  Future<void> _load() async {
    final session = context.read<Session>();
    if (!session.signedIn) return;
    setState(() => _loading = _data == null);
    try {
      final data = await widget.load(session.api);
      if (!mounted) return;
      setState(() {
        _data = data;
        _error = null;
        _loading = false;
      });
    } catch (e) {
      if (!mounted) return;
      setState(() {
        _error = e;
        _loading = false;
      });
    }
  }

  @override
  Widget build(BuildContext context) {
    return AnimatedSwitcher(
      duration: Duration(milliseconds: motionOn(context) ? 380 : 0),
      switchInCurve: Tokens.ease,
      layoutBuilder: (current, previous) => Stack(alignment: Alignment.topCenter, children: [...previous, ?current]),
      child: KeyedSubtree(key: ValueKey(_loading && _data == null ? 'loading' : _data == null ? 'error' : 'data'), child: _body(context)),
    );
  }

  Widget _body(BuildContext context) {
    if (_loading && _data == null) return const SkeletonPage();
    if (_data == null) {
      return ListView(children: [
        EmptyState(
          icon: _error is OfflineException ? Icons.cloud_off_outlined : Icons.error_outline,
          title: _error is OfflineException ? 'No connection' : 'Could not load this',
          message: '$_error',
          action: FilledButton.icon(onPressed: reload, icon: const Icon(Icons.refresh), label: const Text('Try again')),
        ),
      ]);
    }
    return RefreshIndicator(
      onRefresh: reload,
      color: Tokens.accent,
      child: Column(children: [
        // A refresh that failed while the old figures are still on screen.
        if (_error != null)
          MaterialBanner(
            backgroundColor: Tokens.warnBg,
            content: Text('Not up to date: $_error', style: TextStyle(color: Tokens.warn)),
            actions: [TextButton(onPressed: reload, child: const Text('Retry'))],
          ),
        Expanded(child: widget.builder(context, _data as T, reload)),
      ]),
    );
  }
}

/// Standard padding and spacing for a scrolling page of cards.
class PageList extends StatelessWidget {
  const PageList({super.key, required this.children, this.bottomPadding = 96});
  final List<Widget> children;
  final double bottomPadding;

  @override
  Widget build(BuildContext context) {
    return ListView(
      physics: const AlwaysScrollableScrollPhysics(),
      padding: EdgeInsets.fromLTRB(16, 8, 16, bottomPadding),
      children: [
        for (var i = 0; i < children.length; i++) ...[if (i > 0) const SizedBox(height: 14), Rise(index: i, child: children[i])],
      ],
    );
  }
}

/// A short message at the bottom. With [action] it stays a little longer, with a button for what usually comes next.
void toast(BuildContext context, String message, {(String, VoidCallback)? action}) {
  ScaffoldMessenger.of(context)
    ..hideCurrentSnackBar()
    ..showSnackBar(SnackBar(
      content: Text(message),
      behavior: SnackBarBehavior.floating,
      persist: false,
      duration: Duration(seconds: action == null ? 4 : 8),
      action: action == null ? null : SnackBarAction(label: action.$1, onPressed: action.$2),
    ));
}

/// Waits for two answers at once. Unlike a record's own `wait`, a refusal is thrown as it is, so the page can show its sentence.
extension BothOf<A, B> on (Future<A>, Future<B>) {
  Future<(A, B)> get both async {
    final all = await Future.wait<Object?>([$1, $2]);
    return (all[0] as A, all[1] as B);
  }
}

/// Opens a page.
Future<T?> openPage<T>(BuildContext context, Widget page) => Navigator.push<T>(context, MaterialPageRoute(builder: (_) => page));

/// Runs a change against the cloud: a refusal is shown as its message, success as [done]. Returns whether it worked.
Future<bool> act(BuildContext context, Future<void> Function() work, {String? done}) async {
  try {
    await work();
    if (context.mounted && done != null) toast(context, done);
    return true;
  } on ApiException catch (e) {
    if (context.mounted) toast(context, e.message);
  } on OfflineException catch (e) {
    if (context.mounted) toast(context, '$e');
  } catch (e, stack) {
    // A mistake in the app (an answer it could not read): say so instead of looking as if nothing happened.
    FlutterError.reportError(FlutterErrorDetails(exception: e, stack: stack, library: 'coduo admin'));
    if (context.mounted) toast(context, 'Something went wrong. Pull down to refresh and check whether it was done.');
  }
  return false;
}

/// Asks before something that cannot be undone, or that a shop would notice.
Future<bool> confirm(BuildContext context, {required String title, required String message, required String yes, bool danger = false}) async {
  final ok = await showGlassDialog<bool>(
    context,
    (context) => AlertDialog(
      title: Text(title),
      content: Text(message),
      actions: [
        TextButton(onPressed: () => Navigator.pop(context, false), child: const Text('Cancel')),
        FilledButton(
          style: danger ? dangerButton() : null,
          onPressed: () => Navigator.pop(context, true),
          child: Text(yes),
        ),
      ],
    ),
  );
  return ok ?? false;
}

/// A dialog over the console's blurred backdrop: the page behind goes soft and dark, and the dialog springs up into place.
Future<T?> showGlassDialog<T>(BuildContext context, WidgetBuilder builder) {
  final calm = !motionOn(context);
  return showGeneralDialog<T>(
    context: context,
    barrierDismissible: true,
    barrierLabel: MaterialLocalizations.of(context).modalBarrierDismissLabel,
    barrierColor: Colors.transparent,
    transitionDuration: Duration(milliseconds: calm ? 0 : 420),
    pageBuilder: (context, _, _) => builder(context),
    transitionBuilder: (context, a, _, child) {
      final v = Tokens.ease.transform(a.value);
      final pop = a.status == AnimationStatus.reverse ? v : spring.transform(a.value);
      return Stack(children: [
        Positioned.fill(
          child: IgnorePointer(
            child: BackdropFilter(
              filter: ImageFilter.blur(sigmaX: 6 * v, sigmaY: 6 * v),
              child: ColoredBox(color: Tokens.palette.scrim.withValues(alpha: Tokens.palette.scrim.a * v)),
            ),
          ),
        ),
        Opacity(
          opacity: v.clamp(0.0, 1.0),
          child: Transform.translate(offset: Offset(0, 18 * (1 - pop)), child: Transform.scale(scale: .94 + .06 * pop, child: child)),
        ),
      ]);
    },
  );
}

Future<void> openUrl(BuildContext context, String url) async {
  final ok = await launchUrl(Uri.parse(url), mode: LaunchMode.externalApplication).catchError((_) => false);
  if (!ok && context.mounted) toast(context, 'Could not open it on this phone.');
}

Future<void> copyText(BuildContext context, String text, {String done = 'Copied'}) async {
  await Clipboard.setData(ClipboardData(text: text));
  if (context.mounted) toast(context, done);
}

/// A link, key or password the cloud shows only once: copy it or send it on WhatsApp now.
Future<void> showShownOnce(BuildContext context, ShownOnce item) {
  return showModalBottomSheet<void>(
    context: context,
    isScrollControlled: true,
    showDragHandle: true,
    builder: (context) => SafeArea(
      child: Padding(
        padding: const EdgeInsets.fromLTRB(20, 0, 20, 20),
        child: Column(mainAxisSize: MainAxisSize.min, crossAxisAlignment: CrossAxisAlignment.stretch, children: [
          Text(item.title, style: TextStyle(fontSize: 20, fontWeight: FontWeight.w600, color: Tokens.hi)),
          const SizedBox(height: 6),
          MutedText(item.note ?? 'Shown only now. Copy it or send it; if it is lost, make a new one.'),
          const SizedBox(height: 14),
          Container(
            padding: const EdgeInsets.all(14),
            decoration: BoxDecoration(
              color: Tokens.canvas,
              borderRadius: BorderRadius.circular(14),
              border: Border.all(color: Tokens.ok.withAlpha(0x73)),
              boxShadow: [BoxShadow(color: Tokens.ok.withAlpha(0x40), blurRadius: 30, spreadRadius: -12)],
            ),
            child: SelectableText(item.text,
                style: TextStyle(fontFamily: Tokens.mono, fontFamilyFallback: Tokens.monoFallback, fontSize: 14.5, height: 1.4, color: Tokens.hi)),
          ),
          if (item.expiresAt != null) ...[const SizedBox(height: 8), MutedText('Works until ${formatDay(item.expiresAt)}.', size: 13)],
          const SizedBox(height: 16),
          Row(children: [
            Expanded(
              child: OutlinedButton.icon(onPressed: () => copyText(context, item.text), icon: const Icon(Icons.copy, size: 18), label: const Text('Copy')),
            ),
            if (item.whatsAppUrl != null) ...[
              const SizedBox(width: 10),
              Expanded(
                child: FilledButton.icon(
                  onPressed: () => openUrl(context, item.whatsAppUrl!),
                  icon: const Icon(Icons.send, size: 18),
                  label: const Text('WhatsApp'),
                ),
              ),
            ],
          ]),
        ]),
      ),
    ),
  );
}

/// The 24-hour contact strip (the console's signature): one bar per hour, lit teal when a shop PC was heard from, the busiest
/// brightest. The bars grow in from the left when it first shows, and the current hour has a blinking mark under it.
class PulseStrip extends StatelessWidget {
  const PulseStrip(this.cells, {super.key, this.height = 22});
  final List<PulseCell> cells;
  final double height;

  @override
  Widget build(BuildContext context) {
    final most = cells.fold<int>(1, (m, c) => c.contacts > m ? c.contacts : m);
    final n = cells.length;
    return Semantics(
      label: '${cells.where((c) => c.contacts > 0).length} of the last 24 hours with contact',
      child: SizedBox(
        height: height + 6,
        child: TweenAnimationBuilder<double>(
          tween: Tween(begin: 0, end: 1),
          duration: motionOn(context) ? const Duration(milliseconds: 1400) : Duration.zero,
          builder: (context, t, _) => Row(crossAxisAlignment: CrossAxisAlignment.start, children: [
            for (var i = 0; i < n; i++)
              Expanded(child: _PulseBar(cells[i], most, height, Tokens.ease.transform((t * 1.6 - i / n * .6).clamp(0.0, 1.0)), now: i == n - 1)),
          ]),
        ),
      ),
    );
  }
}

class _PulseBar extends StatelessWidget {
  const _PulseBar(this.cell, this.most, this.height, this.grow, {required this.now});
  final PulseCell cell;
  final int most;
  final double height;
  final double grow;
  final bool now;

  @override
  Widget build(BuildContext context) {
    final on = cell.contacts > 0;
    final busy = on && cell.contacts * 2 > most;
    final h = (on ? height * (.45 + .55 * cell.contacts / most) : height) * (.15 + .85 * grow);
    return Padding(
      padding: const EdgeInsets.symmetric(horizontal: 1.5),
      child: Column(children: [
        SizedBox(
          height: height,
          child: Align(
            alignment: Alignment.bottomCenter,
            child: Opacity(
              opacity: (.3 + .7 * grow).clamp(0.0, 1.0),
              child: Container(
                height: h,
                decoration: BoxDecoration(
                  borderRadius: BorderRadius.circular(3),
                  color: on ? null : Tokens.fg.withAlpha(Tokens.isLight ? 0x0F : 0x12),
                  gradient: on
                      ? LinearGradient(
                          begin: Alignment.topCenter,
                          end: Alignment.bottomCenter,
                          colors: busy ? Tokens.palette.pulseBusy : Tokens.palette.pulseOn,
                        )
                      : null,
                  boxShadow: on ? [BoxShadow(color: Tokens.accent.withValues(alpha: busy ? .8 : .55), blurRadius: busy ? 10 : 7, spreadRadius: -3)] : null,
                ),
              ),
            ),
          ),
        ),
        if (now) ...[
          const SizedBox(height: 3),
          SizedBox(height: 3, child: GlowDot(color: Tokens.accent, size: 3, blink: true, period: Duration(milliseconds: 1800))),
        ],
      ]),
    );
  }
}

/// One "needs you" item; tapping it opens what it is about.
class AttentionTile extends StatelessWidget {
  const AttentionTile(this.item, {super.key, this.onTap});
  final Attention item;
  final VoidCallback? onTap;

  @override
  Widget build(BuildContext context) {
    final (fg, bg) = toneColors(item.bad ? Tone.bad : Tone.warn);
    return ListTile(
      onTap: onTap,
      shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(12)),
      contentPadding: const EdgeInsets.symmetric(horizontal: 4),
      leading: Container(
        width: 40,
        height: 40,
        decoration: BoxDecoration(color: bg, shape: BoxShape.circle, border: Border.all(color: fg.withValues(alpha: .35))),
        child: Icon(item.bad ? Icons.error_outline : Icons.schedule, size: 20, color: fg, shadows: [Shadow(color: fg, blurRadius: 8)]),
      ),
      title: Text(item.title, style: TextStyle(fontWeight: FontWeight.w600, color: Tokens.hi, fontSize: 15.5)),
      subtitle: Text(item.reason),
      trailing: onTap == null ? null : Icon(Icons.chevron_right, color: Tokens.muted, semanticLabel: item.action),
    );
  }
}

/// One line of a menu of pages: what it is, how it stands in a few words, and where it leads.
class HubRow extends StatelessWidget {
  const HubRow({super.key, required this.icon, required this.title, this.status, this.pill, this.color, this.onTap});
  final IconData icon;
  final String title;

  /// How it stands, under the title ("2 branches · 1 connected").
  final String? status;
  final Widget? pill;

  /// The icon's colour, for one that needs a look.
  final Color? color;
  final VoidCallback? onTap;

  @override
  Widget build(BuildContext context) {
    final c = color ?? Tokens.accent;
    return ListTile(
      onTap: onTap,
      shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(12)),
      contentPadding: const EdgeInsets.symmetric(horizontal: 4),
      minTileHeight: 60,
      leading: Container(
        width: 40,
        height: 40,
        decoration: BoxDecoration(color: c.withAlpha(0x1C), borderRadius: BorderRadius.circular(13), border: Border.all(color: c.withAlpha(0x40))),
        child: Icon(icon, size: 20, color: c),
      ),
      // The pill sits beside the title, or under it on a narrow phone or with large text: neither squeezes the other.
      title: Wrap(alignment: WrapAlignment.spaceBetween, crossAxisAlignment: WrapCrossAlignment.center, spacing: 8, runSpacing: 3, children: [
        Text(title, style: TextStyle(fontWeight: FontWeight.w600, color: Tokens.hi, fontSize: 15.5)),
        ?pill,
      ]),
      subtitle: status == null ? null : Text(status!),
      trailing: onTap == null ? null : Icon(Icons.chevron_right, color: Tokens.muted, size: 20),
    );
  }
}

/// A search field for a list, with a button that clears it.
class SearchBox extends StatefulWidget {
  const SearchBox({super.key, required this.hint, required this.onChanged});
  final String hint;
  final ValueChanged<String> onChanged;

  @override
  State<SearchBox> createState() => _SearchBoxState();
}

class _SearchBoxState extends State<SearchBox> {
  final _text = TextEditingController();

  @override
  void dispose() {
    _text.dispose();
    super.dispose();
  }

  void _changed() {
    setState(() {});
    widget.onChanged(_text.text);
  }

  @override
  Widget build(BuildContext context) => TextField(
        controller: _text,
        autocorrect: false,
        textInputAction: TextInputAction.search,
        decoration: InputDecoration(
          hintText: widget.hint,
          prefixIcon: const Icon(Icons.search),
          suffixIcon: _text.text.isEmpty
              ? null
              : IconButton(
                  tooltip: 'Clear',
                  icon: const Icon(Icons.close),
                  onPressed: () {
                    _text.clear();
                    _changed();
                  },
                ),
        ),
        onChanged: (_) => _changed(),
      );
}

/// Filter chips on one line that scrolls sideways: (code, label, how many).
class FilterChips extends StatelessWidget {
  const FilterChips({super.key, required this.options, required this.selected, required this.onSelected});
  final List<(String, String, int?)> options;
  final String selected;
  final ValueChanged<String> onSelected;

  @override
  Widget build(BuildContext context) => SingleChildScrollView(
        scrollDirection: Axis.horizontal,
        padding: const EdgeInsets.symmetric(horizontal: 16),
        // A few chips: all built at once, so each can be scrolled to.
        child: Row(children: [
          for (final (code, label, n) in options)
            Padding(
              padding: const EdgeInsetsDirectional.only(end: 8),
              child: ChoiceChip(label: Text(n == null ? label : '$label  $n'), selected: selected == code, onSelected: (_) => onSelected(code)),
            ),
        ]),
      );
}

/// A sheet of things to do, one line each; gives back the code of the one picked.
Future<String?> pickAction(BuildContext context, List<(String, IconData, String, String?)> options, {String? title}) => showModalBottomSheet<String>(
      context: context,
      showDragHandle: true,
      isScrollControlled: true,
      builder: (context) => SafeArea(
        child: SingleChildScrollView(
          padding: const EdgeInsets.fromLTRB(12, 0, 12, 12),
          child: Column(mainAxisSize: MainAxisSize.min, crossAxisAlignment: CrossAxisAlignment.stretch, children: [
            if (title != null)
              Padding(
                padding: const EdgeInsets.fromLTRB(8, 0, 8, 10),
                child: Text(title, style: TextStyle(fontSize: 20, fontWeight: FontWeight.w600, color: Tokens.hi)),
              ),
            for (final (code, icon, label, help) in options) HubRow(icon: icon, title: label, status: help, onTap: () => Navigator.pop(context, code)),
          ]),
        ),
      ),
    );

/// A big number with a small label over it (the money and count tiles). Give [amount] and the figure counts up to it, like the
/// console's (in the provider's money unless [format] says otherwise); or give a ready [value].
class StatTile extends StatelessWidget {
  const StatTile({super.key, required this.label, this.value, this.amount, this.format, this.note, this.color, this.onTap})
      : assert(value != null || amount != null);
  final String label;
  final String? value;
  final double? amount;
  final String Function(double)? format;
  final String? note;

  /// The figure's colour; plain (the brightest text, no glow) when not given.
  final Color? color;
  final VoidCallback? onTap;

  @override
  Widget build(BuildContext context) {
    final color = this.color ?? Tokens.hi;
    final style = TextStyle(
      fontSize: 25,
      fontWeight: FontWeight.w600,
      letterSpacing: -.6,
      color: color,
      fontFeatures: const [FontFeature.tabularFigures()],
      shadows: color == Tokens.hi ? null : [Shadow(color: color.withValues(alpha: .45), blurRadius: 14)],
    );
    return Glass(
      onTap: onTap,
      padding: const EdgeInsets.fromLTRB(16, 14, 16, 14),
      child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
        Text(label, style: TextStyle(color: Tokens.muted, fontSize: 12.5, fontWeight: FontWeight.w500), maxLines: 2),
        const SizedBox(height: 8),
        FittedBox(
          fit: BoxFit.scaleDown,
          alignment: AlignmentDirectional.centerStart,
          child: amount == null ? Text(value!, style: style) : CountUp(amount!, format: format ?? context.money, style: style),
        ),
        if (note != null) ...[const SizedBox(height: 4), Text(note!, style: TextStyle(color: Tokens.muted, fontSize: 12))],
      ]),
    );
  }
}

/// Two tiles side by side.
class TileRow extends StatelessWidget {
  const TileRow(this.left, this.right, {super.key});
  final Widget left;
  final Widget right;

  @override
  Widget build(BuildContext context) =>
      IntrinsicHeight(child: Row(crossAxisAlignment: CrossAxisAlignment.stretch, children: [Expanded(child: left), const SizedBox(width: 14), Expanded(child: right)]));
}

extension SessionMoney on BuildContext {
  /// The provider's currency (from /me), so every amount reads the same.
  String money(double amount) => formatMoney(amount, read<Session>().currency);
}
