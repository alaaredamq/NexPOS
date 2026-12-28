import 'package:flutter/material.dart';

import '../api/models.dart';
import '../theme.dart';
import '../widgets/common.dart';
import '../widgets/console.dart';
import '../widgets/fx.dart';
import 'client_screen.dart';
import 'open.dart';

/// Every client. The search and the filters work on the loaded list, so they answer as you type, and each filter says how many it has.
class ClientsScreen extends StatefulWidget {
  const ClientsScreen({super.key});

  @override
  State<ClientsScreen> createState() => _ClientsScreenState();
}

class _ClientsScreenState extends State<ClientsScreen> {
  static const _filters = [
    ('all', 'All'),
    ('attention', 'Needs you'),
    ('connected', 'Connected'),
    ('waiting', 'Waiting for a link'),
    ('offline', 'POS only'),
    ('menu', 'Menu only'),
  ];

  String _filter = 'all';
  String _search = '';

  static bool _in(ClientRow r, String filter) => filter == 'all' || r.tags.contains(filter);

  /// By name, email or phone; a phone is found however its digits are spaced.
  bool _found(ClientRow r) {
    final q = _search.trim().toLowerCase();
    if (q.isEmpty) return true;
    if (r.name.toLowerCase().contains(q) || (r.email ?? '').toLowerCase().contains(q) || (r.phone ?? '').toLowerCase().contains(q)) return true;
    final digits = q.replaceAll(RegExp(r'[^0-9]'), '');
    return digits.length > 2 && RegExp(r'^[0-9 +()-]+$').hasMatch(q) && (r.phone ?? '').replaceAll(RegExp(r'[^0-9]'), '').contains(digits);
  }

  @override
  Widget build(BuildContext context) {
    return Scaffold(
      appBar: const ConsoleAppBar(title: 'Clients'),
      body: Loader<List<ClientRow>>(
        load: (api) => api.clients(),
        builder: (context, all, reload) {
          final rows = all.where((r) => _in(r, _filter) && _found(r)).toList();
          return Column(children: [
            Padding(
              padding: const EdgeInsets.fromLTRB(16, 4, 16, 8),
              child: SearchBox(hint: 'Search name, phone or email', onChanged: (v) => setState(() => _search = v)),
            ),
            FilterChips(
              options: [for (final (code, label) in _filters) (code, label, all.where((r) => _in(r, code)).length)],
              selected: _filter,
              onSelected: (code) => setState(() => _filter = code),
            ),
            Expanded(
              child: rows.isEmpty
                  ? ListView(children: [
                      if (all.isEmpty)
                        EmptyState(
                          icon: Icons.storefront_outlined,
                          title: 'No clients yet',
                          message: 'Add the first shop you sell to.',
                          action: FilledButton.icon(onPressed: () => newClient(context), icon: const Icon(Icons.add), label: const Text('New client')),
                        )
                      else
                        const EmptyState(icon: Icons.search_off, title: 'No client matches'),
                    ])
                  : ListView.separated(
                      physics: const AlwaysScrollableScrollPhysics(),
                      padding: const EdgeInsets.fromLTRB(16, 8, 16, 24),
                      itemCount: rows.length,
                      separatorBuilder: (_, _) => const SizedBox(height: 10),
                      itemBuilder: (context, i) => Rise(
                        key: ValueKey(rows[i].id),
                        index: i,
                        sideways: true,
                        child: ClientCard(rows[i], onTap: () => openPage<void>(context, ClientScreen(clientId: rows[i].id))),
                      ),
                    ),
            ),
          ]);
        },
      ),
    );
  }
}

class ClientCard extends StatelessWidget {
  const ClientCard(this.row, {super.key, this.onTap});
  final ClientRow row;
  final VoidCallback? onTap;

  @override
  Widget build(BuildContext context) {
    final (tone, label) = planPill(row.state);
    final posOnly = row.type == ClientType.pos && row.state == PlanState.none;
    final sub = [
      row.type == ClientType.online ? (row.branches == 1 ? '1 branch' : '${row.branches} branches') : row.type.label,
      ?row.phone,
    ].join(' · ');
    final attention = row.tags.contains('attention');
    return Glass(
      onTap: onTap,
      radius: 18,
      edge: attention ? Tokens.warn : null,
      padding: const EdgeInsets.fromLTRB(16, 14, 12, 14),
      child: Row(children: [
        Expanded(
          child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
            Row(children: [
              Expanded(
                child: Text(row.name, maxLines: 1, overflow: TextOverflow.ellipsis, style: TextStyle(fontSize: 16.5, fontWeight: FontWeight.w600, color: Tokens.hi)),
              ),
              if (!row.isActive) const Padding(padding: EdgeInsetsDirectional.only(end: 6), child: Pill('inactive')),
              if (attention)
                Padding(
                  padding: EdgeInsetsDirectional.only(end: 6),
                  child: Icon(Icons.error, size: 18, color: Tokens.warn, shadows: [Shadow(color: Tokens.warn, blurRadius: 8)]),
                ),
              posOnly ? const Pill('POS only') : Pill(label, tone: tone, dot: true),
            ]),
            const SizedBox(height: 4),
            Text(sub, style: TextStyle(color: Tokens.muted, fontSize: 13.5)),
            if (!posOnly && row.planNote.isNotEmpty) Text('Online ${row.planNote}', style: TextStyle(color: Tokens.muted, fontSize: 13)),
            if (row.type == ClientType.online) ...[
              const SizedBox(height: 12),
              PulseStrip(row.pulse, height: 18),
              const SizedBox(height: 4),
              Text(
                [
                  'Last contact: ${row.seen}',
                  if (row.products != null) '${row.products} products',
                  if (row.orders != null) '${row.orders} orders',
                ].join(' · '),
                style: TextStyle(color: Tokens.ink2, fontSize: 12.5),
              ),
            ],
          ]),
        ),
        const SizedBox(width: 4),
        Icon(Icons.chevron_right, color: Tokens.muted, size: 20),
      ]),
    );
  }
}
