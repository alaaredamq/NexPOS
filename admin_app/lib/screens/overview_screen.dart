import 'package:flutter/material.dart';
import 'package:provider/provider.dart';

import '../api/models.dart';
import '../state/session.dart';
import '../theme.dart';
import '../util/format.dart';
import '../widgets/common.dart';
import '../widgets/console.dart';
import '../widgets/fx.dart';
import 'demos_screen.dart';
import 'home_screen.dart';
import 'open.dart';

/// Home: what needs you first (shops asking for a demo, ending plans, links, keys), each item one tap from the page that settles
/// it; then this month's money, the plans and the shops' contact over 24 hours, each leading to its section.
class OverviewScreen extends StatelessWidget {
  const OverviewScreen({super.key});

  @override
  Widget build(BuildContext context) {
    void show(int tab) => context.findAncestorStateOfType<HomeScreenState>()?.show(tab);
    return Scaffold(
      appBar: const ConsoleAppBar(title: 'Home'),
      body: Loader<Overview>(
        load: (api) => api.overview(),
        builder: (context, o, reload) => PageList(children: [
          Text(o.summary, style: TextStyle(color: Tokens.ink2, fontSize: 15, height: 1.45)),
          _NeedsYou(o.attention),
          TileRow(
            StatTile(label: 'Collected this month', amount: o.collected, color: Tokens.ok, onTap: () => show(HomeScreenState.finance)),
            StatTile(label: 'Spent this month', amount: o.spent, onTap: () => show(HomeScreenState.finance)),
          ),
          TileRow(
            StatTile(label: 'Profit this month', amount: o.profit, color: o.profit < 0 ? Tokens.bad : Tokens.hi, onTap: () => show(HomeScreenState.finance)),
            StatTile(label: 'Balance', amount: o.balance, color: Tokens.accent, note: 'everything in, minus everything out', onTap: () => show(HomeScreenState.finance)),
          ),
          SectionCard(
            title: 'Online plans',
            trailing: TextButton(onPressed: () => show(HomeScreenState.clients), child: const Text('All clients')),
            children: [
              Row(children: [
                Expanded(child: _Count(o.plansActive, 'active', Tokens.ok)),
                Expanded(child: _Count(o.plansEndingSoon, 'ending soon', Tokens.warn)),
                Expanded(child: _Count(o.plansEnded, 'ended or none', Tokens.muted)),
              ]),
            ],
          ),
          SectionCard(
            title: 'Shops in contact',
            icon: Icons.sensors,
            children: [
              Text('${o.connected} of ${plural(o.clients, 'client')} connected · ${o.litHours} of the last 24 hours with contact',
                  style: TextStyle(color: Tokens.muted)),
              const SizedBox(height: 10),
              PulseStrip(o.pulse, height: 34),
              const SizedBox(height: 10),
              Text('${plural(o.productsHeld, 'product')} and ${plural(o.ordersHeld, 'order')} held in the cloud', style: TextStyle(color: Tokens.muted, fontSize: 13)),
            ],
          ),
        ]),
      ),
    );
  }
}

/// The first few items; the rest on "Show all", so the money below is never far.
class _NeedsYou extends StatefulWidget {
  const _NeedsYou(this.items);
  final List<Attention> items;

  @override
  State<_NeedsYou> createState() => _NeedsYouState();
}

class _NeedsYouState extends State<_NeedsYou> {
  static const _first = 5;
  bool _all = false;

  @override
  Widget build(BuildContext context) {
    final demos = context.read<Session>().demos;
    return ListenableBuilder(
      listenable: demos,
      builder: (context, _) {
        final items = widget.items;
        final count = items.length + demos.open;
        final bad = items.any((a) => a.bad);
        final shown = _all ? items : items.take(_first).toList();
        return SectionCard(
          title: 'Needs you',
          edge: count == 0 ? null : (bad ? Tokens.bad : Tokens.warn),
          trailing: count == 0 ? null : Pill('$count', tone: bad ? Tone.bad : Tone.warn),
          children: [
            if (count == 0)
              Row(children: [
                Icon(Icons.check_circle, color: Tokens.ok, shadows: [Shadow(color: Tokens.ok, blurRadius: 10)]),
                const SizedBox(width: 10),
                const Expanded(child: Text('Nothing needs you right now.', style: TextStyle(fontWeight: FontWeight.w600))),
              ]),
            if (demos.open > 0)
              HubRow(
                icon: Icons.waving_hand_outlined,
                title: demos.open == 1 ? 'A shop asked for a demo' : '${demos.open} shops asked for a demo',
                status: 'Call or WhatsApp them back',
                pill: demos.unseen > 0 ? Pill('${demos.unseen} new', tone: Tone.ok) : null,
                onTap: () => openPage<void>(context, const DemosScreen()),
              ),
            for (final a in shown) AttentionTile(a, onTap: attentionPage(a) == null ? null : () => openAttention(context, a)),
            if (items.length > shown.length)
              Align(
                alignment: AlignmentDirectional.centerStart,
                child: TextButton(onPressed: () => setState(() => _all = true), child: Text('Show all ${items.length}')),
              ),
          ],
        );
      },
    );
  }
}

class _Count extends StatelessWidget {
  const _Count(this.n, this.label, this.color);
  final int n;
  final String label;
  final Color color;

  @override
  Widget build(BuildContext context) => Column(children: [
        CountUp(
          n.toDouble(),
          format: (v) => v.round().toString(),
          style: TextStyle(fontSize: 30, fontWeight: FontWeight.w600, letterSpacing: -.8, color: color, shadows: [Shadow(color: color.withValues(alpha: .5), blurRadius: 16)]),
        ),
        const SizedBox(height: 2),
        Text(label, textAlign: TextAlign.center, style: TextStyle(color: Tokens.muted, fontSize: 12.5)),
      ]);
}
