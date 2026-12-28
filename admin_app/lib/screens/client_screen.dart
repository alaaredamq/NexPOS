import 'package:flutter/material.dart';
import 'package:provider/provider.dart';

import '../api/admin_api.dart';
import '../api/models.dart';
import '../state/session.dart';
import '../theme.dart';
import '../util/format.dart';
import '../widgets/common.dart';
import 'client_form.dart';
import 'client_menu_screen.dart';
import 'client_pages.dart';
import 'licence_screens.dart';
import 'login_sheets.dart';
import 'open.dart';
import 'site_screen.dart';

/// One client: who they are, the few things done most, what needs you or comes next, then one line for each subject with how it
/// stands. Each line opens its own page, so nothing has to be scrolled for.
class ClientScreen extends StatefulWidget {
  const ClientScreen({super.key, required this.clientId});
  final int clientId;

  @override
  State<ClientScreen> createState() => _ClientScreenState();
}

class _ClientScreenState extends State<ClientScreen> {
  /// The loaded client, for the title and the app bar's menu (the page body has its own copy from the loader).
  ClientDetail? _client;

  AdminApi get _api => context.read<Session>().api;

  Future<(ClientDetail, List<Licence>)> _load(AdminApi api) async {
    final (client, licences) = await (api.client(widget.clientId), api.clientLicences(widget.clientId)).both;
    if (mounted) setState(() => _client = client);
    return (client, licences);
  }

  Future<void> _menuAction(String action, ClientDetail c) async {
    switch (action) {
      case 'edit':
        await openPage<bool>(context, EditClientScreen(client: c));
      case 'bought':
        await _bought(c);
      case 'active':
        final off = c.isActive;
        if (!await confirm(context,
            title: off ? 'Deactivate this client?' : 'Reactivate this client?',
            message: off ? 'All their branches are blocked from the cloud and their online menu goes offline. Their shop keeps selling.' : 'Their branches can connect again.',
            yes: off ? 'Deactivate' : 'Reactivate',
            danger: off)) {
          return;
        }
        if (mounted) await act(context, () => _api.setClientActive(c.id, !off), done: off ? 'Client deactivated' : 'Client reactivated');
      case 'remove':
        final sites = c.sites.length;
        if (!await confirm(context,
            title: 'Remove ${c.name}?',
            message: '${sites == 0 ? '' : 'This also removes its ${plural(sites, 'branch', 'branches')} and deletes their cloud copy of the data for good. '}'
                'The subscription and history go too; its payments stay in Finance. Nothing is deleted at the shop, and it keeps selling. This cannot be undone.',
            yes: 'Remove client',
            danger: true)) {
          return;
        }
        if (!mounted) return;
        if (await act(context, () => _api.removeClient(c.id), done: '${c.name} removed') && mounted) Navigator.pop(context);
    }
  }

  /// What they bought, and what they can change to.
  Future<void> _bought(ClientDetail c) async {
    final n = c.sites.length;
    final what = await pickAction(
      context,
      [
        if (c.type == ClientType.pos) ('online-on', Icons.cloud_outlined, 'They bought Online', 'Cloud copy, phone app and online menu'),
        if (c.type == ClientType.menu) ('add-pos', Icons.point_of_sale, 'They bought the POS', 'POS + Online, keeping their menu and months'),
        if (c.type == ClientType.online) ('online-off', Icons.cloud_off_outlined, 'POS only', 'They stopped using Online'),
        if (c.hasPos) ('menu-only', Icons.restaurant_menu, 'Online menu only', 'They have no Coduo POS'),
      ],
      title: 'Now: ${c.type.label}',
    );
    if (what == null || !mounted) return;
    LinkResult? link;
    var done = false;
    switch (what) {
      case 'online-on':
        if (!await confirm(context, title: 'They bought Online?', message: c.sites.isEmpty ? 'Their first branch is added, with a connection link to send them.' : 'Their branches are followed again.', yes: 'Turn on')) return;
        if (mounted) done = await act(context, () async => link = await _api.setOnline(c.id, true), done: 'Online turned on');
      case 'online-off':
        if (!await confirm(context, title: 'Make this client POS only?', message: 'For a shop that stopped using Online. Its branches and cloud data stay; you are just no longer asked about them.', yes: 'POS only')) return;
        if (mounted) await act(context, () => _api.setOnline(c.id, false), done: 'Now POS only');
      case 'add-pos':
        if (!await confirm(context, title: 'They bought the POS?', message: 'They become POS + Online, keeping their months and their menu. Their first branch is added, with a connection link to send them; issue their licence key as usual.', yes: 'Add the POS')) return;
        if (mounted) done = await act(context, () async => link = await _api.addPos(c.id), done: 'Now POS + Online');
      case 'menu-only':
        final gone = n == 0 ? '' : 'Its ${n == 1 ? 'branch' : '$n branches'} that never connected ${n == 1 ? 'is' : 'are'} removed. ';
        if (!await confirm(context,
            title: 'Make this client online menu only?',
            message: 'For a shop that bought only the online menu, with no Coduo POS. ${gone}Its Online months, menu and phone logins stay. Refused if a branch has connected or a licence key is on record.',
            yes: 'Online menu only')) {
          return;
        }
        if (mounted) await act(context, () => _api.makeMenuOnly(c.id), done: 'Now online menu only');
    }
    if (done && link != null && mounted) await showConnectionLink(context, c.name, link!);
  }

  @override
  Widget build(BuildContext context) {
    final c = _client;
    return Scaffold(
      appBar: AppBar(
        title: Text(c?.name ?? ''),
        actions: [
          if (c != null)
            PopupMenuButton<String>(
              tooltip: 'More',
              onSelected: (a) => _menuAction(a, c),
              itemBuilder: (_) => [
                const PopupMenuItem(value: 'edit', child: Text('Edit details')),
                const PopupMenuItem(value: 'bought', child: Text('Change what they bought')),
                PopupMenuItem(value: 'active', child: Text(c.isActive ? 'Deactivate client' : 'Reactivate client')),
                PopupMenuItem(value: 'remove', child: Text('Remove client', style: TextStyle(color: Tokens.bad))),
              ],
            ),
        ],
      ),
      body: Loader<(ClientDetail, List<Licence>)>(
        load: _load,
        builder: (context, page, reload) {
          final (c, licences) = page;
          final next = _nextSteps(c, licences);
          return PageList(bottomPadding: 32, children: [
            _Header(c),
            _QuickActions(c, licences),
            if (c.attention.isNotEmpty)
              SectionCard(
                title: 'Needs you',
                edge: c.attention.any((a) => a.bad) ? Tokens.bad : Tokens.warn,
                children: [for (final a in c.attention) AttentionTile(a, onTap: () => _openOwn(context, c, a))],
              ),
            if (next.isNotEmpty) SectionCard(title: next.length == 1 ? 'Next step' : 'Next steps', edge: Tokens.accent, children: next),
            _Subjects(c, licences, onBought: () => _bought(c)),
          ]);
        },
      ),
    );
  }

  /// An item about this client that leads to this very page is about Online: its end date is set there.
  void _openOwn(BuildContext context, ClientDetail c, Attention a) {
    final page = attentionPage(a);
    openPage<void>(context, page == null || page is ClientScreen ? ClientOnlineScreen(clientId: c.id, clientName: c.name) : page);
  }

  /// What is still missing for a client just added (or never finished), in the order it is done.
  List<Widget> _nextSteps(ClientDetail c, List<Licence> licences) => [
        if (c.hasPos && licences.isEmpty)
          HubRow(
            icon: Icons.key,
            title: 'Issue their licence key',
            status: 'The POS needs one on the shop PC',
            onTap: () => openPage<bool>(context, IssueLicenceScreen(clientId: c.id, clientName: c.name)),
          ),
        if (c.hasOnline && c.subscription == null)
          HubRow(icon: Icons.event, title: 'Set the last day of Online', status: 'Nothing online works until then', onTap: () => changeEndDate(context, c)),
        if (c.hasOnline && c.logins.isEmpty)
          HubRow(
            icon: Icons.person_add_alt,
            title: 'Add their phone login',
            status: c.type == ClientType.menu ? 'To edit their menu on the owner website' : 'For the phone app and the owner website',
            onTap: () => addLogin(context, c),
          ),
      ];
}

class _Header extends StatelessWidget {
  const _Header(this.c);
  final ClientDetail c;

  @override
  Widget build(BuildContext context) {
    final contact = [?c.phone, ?c.email].where((x) => x.trim().isNotEmpty).join(' · ');
    return Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
      Wrap(spacing: 6, runSpacing: 6, children: [
        Pill(c.type.label, tone: Tone.info),
        if (!c.isActive) const Pill('inactive', tone: Tone.bad),
      ]),
      const SizedBox(height: 8),
      Text(contact.isEmpty ? 'No contact details' : contact, style: TextStyle(color: Tokens.muted)),
      if ((c.notes ?? '').trim().isNotEmpty) ...[const SizedBox(height: 4), PlainText(c.notes!, style: TextStyle(color: Tokens.ink2, height: 1.4))],
    ]);
  }
}

/// The few things done most, one tap away: call, message, record a payment, renew.
class _QuickActions extends StatelessWidget {
  const _QuickActions(this.c, this.licences);
  final ClientDetail c;
  final List<Licence> licences;

  /// The key a POS-only client renews: the one that ends first among those in force.
  Licence? get _toRenew {
    final current = licences.where((l) => l.status != 'Superseded' && l.validUntil != null).toList()..sort((a, b) => a.validUntil!.compareTo(b.validUntil!));
    return current.firstOrNull;
  }

  @override
  Widget build(BuildContext context) {
    final phone = c.phone?.trim() ?? '';
    final whatsApp = whatsAppLink(phone);
    return Row(crossAxisAlignment: CrossAxisAlignment.start, children: [
      if (phone.isNotEmpty) _Quick(Icons.call, 'Call', () => openUrl(context, 'tel:${phone.replaceAll(' ', '')}')),
      if (whatsApp != null) _Quick(Icons.chat_outlined, 'WhatsApp', () => openUrl(context, whatsApp)),
      _Quick(Icons.payments_outlined, 'Payment', () => recordPayment(context, c)),
      if (c.hasOnline)
        _Quick(Icons.event_repeat, 'Renew', () => changeEndDate(context, c))
      else
        _Quick(Icons.key, _toRenew == null ? 'Issue key' : 'Renew',
            () => openPage<bool>(context, _toRenew == null ? IssueLicenceScreen(clientId: c.id, clientName: c.name) : IssueLicenceScreen(renewId: _toRenew!.id))),
    ]);
  }
}

class _Quick extends StatelessWidget {
  const _Quick(this.icon, this.label, this.onTap);
  final IconData icon;
  final String label;
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) => Expanded(
        child: Semantics(
          button: true,
          child: InkWell(
            borderRadius: BorderRadius.circular(16),
            onTap: onTap,
            child: Padding(
              padding: const EdgeInsets.symmetric(vertical: 6),
              child: Column(children: [
                Container(
                  width: 50,
                  height: 50,
                  decoration: BoxDecoration(
                    shape: BoxShape.circle,
                    border: Border.all(color: Tokens.accent.withAlpha(0x59)),
                    gradient: LinearGradient(begin: Alignment.topCenter, end: Alignment.bottomCenter, colors: [Tokens.accent.withAlpha(0x2E), Tokens.navy.withAlpha(0x14)]),
                  ),
                  child: Icon(icon, size: 22, color: Tokens.accent),
                ),
                const SizedBox(height: 7),
                Text(label, textAlign: TextAlign.center, maxLines: 1, overflow: TextOverflow.ellipsis, style: TextStyle(fontSize: 12.5, fontWeight: FontWeight.w500, color: Tokens.ink2)),
              ]),
            ),
          ),
        ),
      );
}

/// One line per subject, saying how it stands.
class _Subjects extends StatelessWidget {
  const _Subjects(this.c, this.licences, {required this.onBought});
  final ClientDetail c;
  final List<Licence> licences;
  final VoidCallback onBought;

  String get _online {
    final sub = c.subscription;
    if (sub == null) return 'No end date yet';
    final when = '${formatDay(sub.expiresAt)}, ${until(sub.expiresAt)}';
    return switch (c.state) {
      PlanState.expired || PlanState.grace => 'Ended $when',
      _ => 'Ends $when',
    };
  }

  /// The one closest to a problem speaks for all of them.
  Licence? get _worst {
    final current = licences.where((l) => l.status != 'Superseded').toList();
    if (current.isEmpty) return null;
    int rank(Licence l) => switch (licenceTone(l.status)) { Tone.bad => 0, Tone.warn => 1, _ => 2 };
    current.sort((a, b) => rank(a).compareTo(rank(b)));
    return current.first;
  }

  String get _licences {
    final current = licences.where((l) => l.status != 'Superseded').toList();
    if (current.isEmpty) return 'No key on record';
    final l = _worst!;
    if (current.length == 1) return '${l.plan} · ${l.kind} · ${l.timeLimited ? 'ends' : 'updates until'} ${formatDay(l.validUntil)}';
    return '${current.length} keys';
  }

  @override
  Widget build(BuildContext context) {
    final (tone, label) = planPill(c.state);
    final connected = c.sites.where((s) => s.connected).length;
    final worst = _worst;
    void open(Widget page) => openPage<void>(context, page);
    return SectionCard(padding: const EdgeInsets.fromLTRB(14, 8, 14, 8), children: [
      if (c.hasOnline) ...[
        HubRow(
          icon: Icons.cloud_outlined,
          title: 'Online subscription',
          status: _online,
          pill: Pill(label, tone: tone, dot: true),
          onTap: () => open(ClientOnlineScreen(clientId: c.id, clientName: c.name)),
        ),
        HubRow(
          icon: Icons.restaurant_menu,
          title: 'Online menu',
          status: c.menuLive ? 'See it, fill it in, import from Excel' : 'Offline: Online is not running',
          pill: c.menuLive ? null : const Pill('offline', tone: Tone.bad),
          onTap: () => open(ClientMenuScreen(clientId: c.id, clientName: c.name)),
        ),
      ],
      if (c.type == ClientType.online)
        HubRow(
          icon: Icons.store_mall_directory_outlined,
          title: 'Branches',
          status: c.sites.isEmpty
              ? 'None yet'
              : c.sites.length == 1
                  ? '${c.sites.single.name} · ${c.sites.single.connectionLabel.toLowerCase()}'
                  : '${c.sites.length} branches · $connected connected',
          onTap: () => open(ClientBranchesScreen(clientId: c.id, clientName: c.name)),
        ),
      if (c.hasPos || licences.isNotEmpty)
        HubRow(
          icon: Icons.key_outlined,
          title: 'Licences',
          status: _licences,
          pill: worst == null ? null : Pill(worst.statusLabel, tone: licenceTone(worst.status)),
          onTap: () => open(ClientLicencesScreen(clientId: c.id, clientName: c.name)),
        ),
      HubRow(
        icon: Icons.payments_outlined,
        title: 'Payments',
        status: c.paymentCount == 0
            ? 'Nothing recorded yet'
            : '${context.money(c.paymentsTotal)} in all${c.lastPayment == null ? '' : ' · last ${formatDay(c.lastPayment!.date)}'}',
        onTap: () => open(ClientPaymentsScreen(clientId: c.id, clientName: c.name)),
      ),
      if (c.hasOnline)
        HubRow(
          icon: Icons.phone_iphone,
          title: 'Phone logins',
          status: c.logins.isEmpty ? 'None yet' : plural(c.logins.length, 'login'),
          onTap: () => open(ClientLoginsScreen(clientId: c.id, clientName: c.name)),
        ),
      HubRow(icon: Icons.shopping_bag_outlined, title: 'What they bought', status: c.type.label, onTap: onBought),
      HubRow(icon: Icons.history, title: 'History', status: 'Everything done for this client', onTap: () => open(ClientHistoryScreen(clientId: c.id, clientName: c.name))),
    ]);
  }
}
