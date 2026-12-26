import 'package:flutter/material.dart';

import '../api/models.dart';
import '../theme.dart';
import '../util/format.dart';
import '../widgets/common.dart';
import '../widgets/console.dart';
import '../widgets/fx.dart';
import 'client_menu_screen.dart';

/// Whether guests can open the menu, in a word.
(Tone, String) menuPill(MenuRow r) => switch (r.state) {
      'none' => (Tone.none, 'No menu yet'),
      'draft' => (Tone.warn, 'Not published'),
      _ => r.live ? (Tone.ok, 'Live') : (Tone.bad, 'Offline'),
    };

/// Every client's online menu in one list, to open any of them and fill it in for the shop.
class MenusScreen extends StatefulWidget {
  const MenusScreen({super.key});

  @override
  State<MenusScreen> createState() => _MenusScreenState();
}

class _MenusScreenState extends State<MenusScreen> {
  static const _filters = [
    ('all', 'All'),
    ('published', 'Published'),
    ('draft', 'Not published'),
    ('none', 'No menu yet'),
    ('offline', 'Offline'),
    ('empty', 'No items'),
  ];

  String _filter = 'all';
  String _search = '';

  static bool _in(MenuRow r, String filter) => switch (filter) {
        'all' => true,
        'offline' => r.published && !r.live,
        'empty' => r.menu != null && r.menu!.items == 0,
        _ => r.state == filter,
      };

  bool _found(MenuRow r) {
    final q = _search.trim().toLowerCase();
    return q.isEmpty || r.clientName.toLowerCase().contains(q) || (r.menu?.title ?? '').toLowerCase().contains(q) || (r.menu?.slug ?? '').contains(q);
  }

  @override
  Widget build(BuildContext context) {
    return Scaffold(
      appBar: AppBar(title: const Text('Online menus')),
      body: Loader<List<MenuRow>>(
        load: (api) => api.menus(),
        builder: (context, all, reload) {
          final rows = all.where((r) => _in(r, _filter) && _found(r)).toList();
          return Column(children: [
            Padding(
              padding: const EdgeInsets.fromLTRB(16, 4, 16, 8),
              child: SearchBox(hint: 'Search clients or menus', onChanged: (v) => setState(() => _search = v)),
            ),
            FilterChips(
              options: [for (final (code, label) in _filters) (code, label, all.where((r) => _in(r, code)).length)],
              selected: _filter,
              onSelected: (code) => setState(() => _filter = code),
            ),
            Expanded(
              child: rows.isEmpty
                  ? ListView(children: [
                      EmptyState(
                        icon: Icons.restaurant_menu,
                        title: all.isEmpty ? 'No online menus' : 'No menu matches',
                        message: all.isEmpty ? 'A client with Online gets a menu; it shows here.' : null,
                      ),
                    ])
                  : ListView.separated(
                      physics: const AlwaysScrollableScrollPhysics(),
                      padding: const EdgeInsets.fromLTRB(16, 8, 16, 32),
                      itemCount: rows.length,
                      separatorBuilder: (_, _) => const SizedBox(height: 10),
                      itemBuilder: (context, i) => Rise(key: ValueKey(rows[i].clientId), index: i, sideways: true, child: _MenuCard(rows[i])),
                    ),
            ),
          ]);
        },
      ),
    );
  }
}

class _MenuCard extends StatelessWidget {
  const _MenuCard(this.r);
  final MenuRow r;

  @override
  Widget build(BuildContext context) {
    final m = r.menu;
    final (tone, label) = menuPill(r);
    final small = TextStyle(color: Tokens.muted, fontSize: 13.5);
    return Glass(
      radius: 18,
      padding: const EdgeInsets.fromLTRB(16, 14, 12, 14),
      onTap: () => openPage<void>(context, ClientMenuScreen(clientId: r.clientId, clientName: r.clientName, showClient: true)),
      child: Row(children: [
        Expanded(
          child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
            Row(children: [
              Expanded(child: Text(r.clientName, maxLines: 1, overflow: TextOverflow.ellipsis, style: TextStyle(fontSize: 16.5, fontWeight: FontWeight.w600, color: Tokens.hi))),
              if (!r.isActive) const Padding(padding: EdgeInsetsDirectional.only(end: 6), child: Pill('inactive')),
              Pill(label, tone: tone, dot: r.live && r.published),
            ]),
            const SizedBox(height: 4),
            if (m == null)
              Text(r.type.label, style: small)
            else ...[
              Text([plural(m.items, 'item'), plural(m.sections, 'section'), if (m.noPicture > 0) '${m.noPicture} without a picture'].join(' · '), style: small),
              Text('Changed ${ago(m.updatedAt)}${m.fromPos ? ' · follows the POS' : ''}', style: small),
            ],
          ]),
        ),
        const SizedBox(width: 4),
        Icon(Icons.chevron_right, color: Tokens.muted, size: 20),
      ]),
    );
  }
}
