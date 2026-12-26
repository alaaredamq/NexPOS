import 'package:flutter/material.dart';
import 'package:provider/provider.dart';

import '../api/models.dart';
import '../state/session.dart';
import '../theme.dart';
import '../util/format.dart';
import '../widgets/common.dart';
import 'client_pages.dart';
import 'client_screen.dart';
import 'menu_import_screen.dart';
import 'menus_screen.dart' show menuPill;

/// One client's online menu: whether guests can open it, what is in it, and filling it in for them.
class ClientMenuScreen extends StatelessWidget {
  const ClientMenuScreen({super.key, required this.clientId, required this.clientName, this.showClient = false});
  final int clientId;
  final String clientName;

  /// Offers the client's page (when opened from the list of all menus).
  final bool showClient;

  @override
  Widget build(BuildContext context) {
    final cloud = context.read<Session>().cloudUrl;
    return Scaffold(
      appBar: AppBar(title: PageTitle('Online menu', clientName)),
      body: Loader<MenuRow?>(
        load: (api) async => (await api.menus()).where((m) => m.clientId == clientId).firstOrNull,
        builder: (context, r, reload) {
          if (r == null) {
            return ListView(children: const [EmptyState(icon: Icons.restaurant_menu, title: 'No online menu', message: 'A client gets one when they have Online.')]);
          }
          final m = r.menu;
          final (tone, label) = menuPill(r);
          return PageList(bottomPadding: 24, children: [
            SectionCard(
              title: 'Menu',
              trailing: Pill(label, tone: tone, dot: r.live && r.published),
              children: m == null
                  ? const [MutedText('It is made the first time the editor is opened, or when items are imported.')]
                  : [
                      PlainText(m.title, style: TextStyle(fontSize: 21, fontWeight: FontWeight.w600, color: Tokens.hi)),
                      Text('/m/${m.slug}', style: TextStyle(color: Tokens.muted)),
                      const SizedBox(height: 10),
                      InfoRow('Items', [plural(m.items, 'item'), if (m.hidden > 0) '${m.hidden} hidden'].join(' · ')),
                      InfoRow('Sections', '${m.sections}'),
                      if (m.noPicture > 0) InfoRow('No picture', plural(m.noPicture, 'item')),
                      InfoRow('Filled in', m.fromPos ? 'from the shop\'s POS' : 'by hand'),
                      InfoRow('Last change', ago(m.updatedAt)),
                    ],
            ),
            if (!r.live)
              SectionCard(
                title: 'Guests cannot open it',
                edge: Tokens.warn,
                children: [
                  MutedText(r.isActive ? 'Online is not running for this client. Set the last day they paid for and the menu opens.' : 'This client is deactivated.'),
                  if (r.isActive) ...[
                    const SizedBox(height: 12),
                    OutlinedButton(
                      onPressed: () => openPage<void>(context, ClientOnlineScreen(clientId: clientId, clientName: clientName)),
                      child: const Text('Online subscription'),
                    ),
                  ],
                ],
              ),
            SectionCard(padding: const EdgeInsets.fromLTRB(14, 8, 14, 8), children: [
              if (m != null)
                HubRow(
                  icon: Icons.visibility_outlined,
                  title: 'See the menu',
                  status: r.published ? 'As guests see it' : 'As guests will see it, before it is published',
                  onTap: () => openUrl(context, r.published && r.live ? m.url : m.previewUrl),
                ),
              HubRow(
                icon: Icons.edit_outlined,
                title: 'Edit the menu',
                status: 'In the browser, signed in to the console there',
                onTap: () => openUrl(context, '$cloud${r.editorPath}'),
              ),
              HubRow(
                icon: Icons.upload_file_outlined,
                title: 'Import items from Excel',
                status: 'Check every item before it is added',
                onTap: () => openPage<void>(context, MenuImportScreen(clientId: clientId, clientName: clientName, editorUrl: '$cloud${r.editorPath}')),
              ),
              if (showClient)
                HubRow(
                  icon: Icons.storefront_outlined,
                  title: 'Open the client',
                  status: r.type.label,
                  onTap: () => openPage<void>(context, ClientScreen(clientId: clientId)),
                ),
            ]),
          ]);
        },
      ),
    );
  }
}
