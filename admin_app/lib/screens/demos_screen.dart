import 'dart:async';

import 'package:flutter/material.dart';
import 'package:provider/provider.dart';

import '../api/admin_api.dart';
import '../api/models.dart';
import '../state/session.dart';
import '../theme.dart';
import '../util/format.dart';
import '../widgets/common.dart';
import '../widgets/console.dart';
import '../widgets/fx.dart';
import 'open.dart';

/// Shops that sent the demo slip on the landing page: call or WhatsApp them back, mark them done, or make them a client.
/// Opening this page clears the badge on Home.
class DemosScreen extends StatefulWidget {
  const DemosScreen({super.key});

  @override
  State<DemosScreen> createState() => _DemosScreenState();
}

class _DemosScreenState extends State<DemosScreen> {
  static const _shows = [('open', 'To call back', null), ('done', 'Done', null), ('all', 'All', null)];

  final _list = GlobalKey<LoaderState<DemoList>>();
  late final Session _session = context.read<Session>();
  String _show = 'open';

  /// The ones nobody had opened when they reached this page keep a "New" mark while it stays open.
  final Set<int> _fresh = {};

  @override
  void initState() {
    super.initState();
    _session.demos.addListener(_more);
  }

  @override
  void dispose() {
    _session.demos.removeListener(_more);
    super.dispose();
  }

  /// A request came in while this page is open.
  void _more() {
    if (_session.demos.unseen > 0) _list.currentState?.reload();
  }

  Future<DemoList> _load(AdminApi api) async {
    final list = await api.demoRequests(show: _show);
    _fresh.addAll([for (final d in list.items) if (d.seenAt == null) d.id]);
    if (list.unseen > 0) {
      // The badge just stays until the next visit when this fails.
      unawaited(api.seeDemoRequests().then((_) => _session.demos.seen(), onError: (_) {}));
    }
    return list;
  }

  @override
  Widget build(BuildContext context) {
    return Scaffold(
      appBar: AppBar(title: const Text('Demo requests')),
      body: Column(children: [
        Padding(
          padding: const EdgeInsets.only(top: 4, bottom: 4),
          child: Align(
            alignment: AlignmentDirectional.centerStart,
            child: FilterChips(
              options: _shows,
              selected: _show,
              onSelected: (code) {
                setState(() => _show = code);
                _list.currentState?.reload();
              },
            ),
          ),
        ),
        Expanded(
          child: Loader<DemoList>(
            key: _list,
            load: _load,
            builder: (context, list, reload) => ListView(
              physics: const AlwaysScrollableScrollPhysics(),
              padding: const EdgeInsets.fromLTRB(16, 6, 16, 32),
              children: [
                if (list.items.isEmpty)
                  EmptyState(
                    icon: Icons.waving_hand_outlined,
                    title: switch (_show) { 'done' => 'Nothing marked done yet', 'all' => 'No demo requests yet', _ => 'No one to call back' },
                    message: 'When a shop asks for a demo on the website, it shows here and the Home tab gets a badge.',
                  ),
                for (final (i, d) in list.items.indexed)
                  Padding(
                    padding: const EdgeInsets.only(bottom: 12),
                    child: Rise(key: ValueKey(d.id), index: i, child: _DemoCard(d, isNew: _fresh.contains(d.id))),
                  ),
                const SizedBox(height: 4),
                _EmailLine(list),
              ],
            ),
          ),
        ),
      ]),
    );
  }
}

class _DemoCard extends StatelessWidget {
  const _DemoCard(this.d, {required this.isNew});
  final DemoRequest d;
  final bool isNew;

  /// The chat, with the cloud's greeting. The cloud takes the number as typed, and a Lebanese one is usually typed without its
  /// country code, which WhatsApp needs.
  String? get _whatsApp => whatsAppLink(d.phone, text: Uri.tryParse(d.whatsAppLink ?? '')?.queryParameters['text']);

  Future<void> _setDone(BuildContext context) {
    final api = context.read<Session>().api;
    return act(context, () => api.setDemoDone(d.id, !d.done), done: d.done ? 'Back on the list' : 'Marked done');
  }

  Future<void> _delete(BuildContext context) async {
    final api = context.read<Session>().api;
    if (!await confirm(context, title: 'Delete this request?', message: "${d.name ?? d.phone}'s request goes for good.", yes: 'Delete', danger: true)) return;
    if (context.mounted) await act(context, () => api.deleteDemoRequest(d.id), done: 'Request deleted');
  }

  @override
  Widget build(BuildContext context) {
    return Glass(
      radius: 18,
      edge: isNew ? Tokens.ok : null,
      padding: const EdgeInsets.fromLTRB(16, 10, 8, 14),
      child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
        Row(children: [
          Expanded(
            child: Wrap(spacing: 8, runSpacing: 4, crossAxisAlignment: WrapCrossAlignment.center, children: [
              PlainText(d.name ?? 'No name given', style: TextStyle(fontSize: 16.5, fontWeight: FontWeight.w600, color: Tokens.hi)),
              if (isNew) const Pill('New', tone: Tone.ok),
              if (d.done) const Pill('Done'),
              if (d.plan != null) Pill(d.plan!, tone: Tone.info),
            ]),
          ),
          PopupMenuButton<String>(
            tooltip: 'More',
            onSelected: (a) => switch (a) {
              'client' => newClient(context, from: d),
              'done' => _setDone(context),
              _ => _delete(context),
            },
            itemBuilder: (_) => [
              const PopupMenuItem(value: 'client', child: Text('Make them a client')),
              PopupMenuItem(value: 'done', child: Text(d.done ? 'Put back on the list' : 'Mark done')),
              PopupMenuItem(value: 'delete', child: Text('Delete', style: TextStyle(color: Tokens.bad))),
            ],
          ),
        ]),
        Padding(
          padding: const EdgeInsetsDirectional.only(end: 8),
          child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
            PlainText(d.business, style: TextStyle(color: Tokens.ink, height: 1.4)),
            const SizedBox(height: 4),
            Text('${d.phone} · ${ago(d.createdAt)}', style: TextStyle(color: Tokens.muted, fontSize: 13)),
            const SizedBox(height: 12),
            Row(children: [
              if (_whatsApp case final link?) ...[
                Expanded(child: FilledButton(style: _tight, onPressed: () => openUrl(context, link), child: const Text('WhatsApp'))),
                const SizedBox(width: 8),
              ],
              if (d.phoneLink != null) ...[
                Expanded(child: OutlinedButton(style: _tight, onPressed: () => openUrl(context, d.phoneLink!), child: const Text('Call'))),
                const SizedBox(width: 8),
              ],
              Expanded(child: OutlinedButton(style: _tight, onPressed: () => _setDone(context), child: Text(d.done ? 'Reopen' : 'Done'))),
            ]),
          ]),
        ),
      ]),
    );
  }

  static const _tight = ButtonStyle(padding: WidgetStatePropertyAll(EdgeInsets.symmetric(horizontal: 6)), minimumSize: WidgetStatePropertyAll(Size(40, 44)));
}

/// Whether the server also emails each request (set there, in cloud.settings.json), with a way to try it.
class _EmailLine extends StatefulWidget {
  const _EmailLine(this.list);
  final DemoList list;

  @override
  State<_EmailLine> createState() => _EmailLineState();
}

class _EmailLineState extends State<_EmailLine> {
  bool _busy = false;

  Future<void> _test() async {
    final api = context.read<Session>().api;
    setState(() => _busy = true);
    var to = const <String>[];
    final ok = await act(context, () async => to = await api.sendDemoTestEmail());
    if (!mounted) return;
    setState(() => _busy = false);
    if (ok) toast(context, 'Test email sent to ${to.join(', ')}');
  }

  @override
  Widget build(BuildContext context) {
    final l = widget.list;
    return Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
      MutedText(
        l.emailOn
            ? 'Each new request is also emailed to ${l.emailTo.join(', ')}.'
            : 'Email alerts are off. They are turned on in the server\'s settings (Cloud:Mail in cloud.settings.json).',
        size: 13,
      ),
      if (l.emailOn) TextButton(onPressed: _busy ? null : _test, child: Text(_busy ? 'Sending...' : 'Send a test email')),
    ]);
  }
}
