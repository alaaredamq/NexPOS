// The pages behind a client's page, one subject each: Online, branches, licences, payments, history. Each loads its own data and
// loads again after any change in the app.
import 'package:flutter/material.dart';
import 'package:provider/provider.dart';

import '../api/admin_api.dart';
import '../api/models.dart';
import '../state/session.dart';
import '../theme.dart';
import '../util/format.dart';
import '../widgets/common.dart';
import '../widgets/console.dart';
import 'client_menu_screen.dart';
import 'licence_screens.dart';
import 'payment_forms.dart';
import 'site_screen.dart';

/// A page about one client: the title over their name, what it shows (the client, and [load]'s own data), and its main action.
class ClientPage<T> extends StatefulWidget {
  const ClientPage({super.key, required this.title, required this.clientId, this.clientName, required this.load, required this.body, this.action});
  final String title;
  final int clientId;

  /// Shown until the client is loaded, when the page before already knew it.
  final String? clientName;
  final Future<T> Function(AdminApi api) load;
  final Widget Function(BuildContext context, ClientDetail client, T data) body;
  final (String, IconData, void Function(BuildContext context, ClientDetail client))? action;

  @override
  State<ClientPage<T>> createState() => _ClientPageState<T>();
}

class _ClientPageState<T> extends State<ClientPage<T>> {
  ClientDetail? _client;

  Future<(ClientDetail, T)> _load(AdminApi api) async {
    final (client, data) = await (api.client(widget.clientId), widget.load(api)).both;
    if (mounted) setState(() => _client = client);
    return (client, data);
  }

  @override
  Widget build(BuildContext context) {
    final c = _client;
    final action = widget.action;
    return Scaffold(
      appBar: AppBar(title: PageTitle(widget.title, c?.name ?? widget.clientName)),
      floatingActionButton: c == null || action == null ? null : GlowFab(label: action.$1, icon: action.$2, onPressed: () => action.$3(context, c)),
      body: Loader<(ClientDetail, T)>(load: _load, builder: (context, data, _) => widget.body(context, data.$1, data.$2)),
    );
  }
}

/// A page that needs only the client.
Future<void> noMore(AdminApi api) async {}

/// What this client usually pays for, ticked to start with.
String usualPurpose(ClientType type) => switch (type) {
      ClientType.pos => 'POS licence',
      ClientType.menu => 'Online menu',
      ClientType.online => 'Online subscription',
    };

Future<void> recordPayment(BuildContext context, ClientDetail c, {String? purpose}) =>
    openPage<bool>(context, PaymentFormScreen(clientId: c.id, clientName: c.name, purposes: [purpose ?? usualPurpose(c.type)]));

/// Any day they paid up to: later renews, earlier corrects a mistake (asked as "Shorten"). The question says how long that is, and
/// after a renewal the payment is one tap away.
Future<void> changeEndDate(BuildContext context, ClientDetail c) async {
  final api = context.read<Session>().api;
  final today = dayOf(DateTime.now());
  final ends = c.subscription?.expiresAt;
  final current = ends != null && !dayOf(ends).isBefore(today) ? dayOf(ends) : null;
  final picked = await showDatePicker(
    context: context,
    helpText: 'LAST DAY OF ONLINE',
    initialDate: current ?? today,
    firstDate: today,
    lastDate: addMonths(today, 60),
  );
  if (picked == null || !context.mounted) return;
  final day = dayOf(picked);
  if (current != null && day == current) return;
  final shorter = current != null && day.isBefore(current);
  final fromToday = day == today ? 'Ends today' : '${span(today, day)} from today';
  final against = current == null ? '' : ' (${span(day, current)} ${shorter ? 'shorter' : 'more'} than now)';
  if (!await confirm(context,
      title: shorter ? 'Shorten Online to ${formatDay(day)}?' : 'Online ends ${formatDay(day)}?',
      message: '$fromToday$against. Online runs to the end of that day, then a grace week.'
          '${shorter ? ' Use this to correct a mistake; to stop Online now, suspend it.' : ''}',
      yes: shorter ? 'Shorten' : 'Save',
      danger: shorter)) {
    return;
  }
  if (!context.mounted) return;
  Subscription? sub;
  if (await act(context, () async => sub = await api.setEndDate(c.id, day)) && context.mounted) {
    toast(
      context,
      'Online now ends ${formatDay(day)}${sub?.suspended == true ? '. Still suspended: resume it to switch it on' : ''}',
      action: shorter ? null : ('Record payment', () => recordPayment(context, c, purpose: c.type == ClientType.menu ? 'Online menu' : 'Online subscription')),
    );
  }
}

/// The Online subscription: state, end, its end date picked on a calendar, suspend.
class ClientOnlineScreen extends StatelessWidget {
  const ClientOnlineScreen({super.key, required this.clientId, this.clientName});
  final int clientId;
  final String? clientName;

  Future<void> _suspend(BuildContext context, ClientDetail c, bool suspend) async {
    final api = context.read<Session>().api;
    final menuOnly = c.type == ClientType.menu;
    if (!await confirm(context,
        title: suspend ? 'Suspend Online?' : 'Resume Online?',
        message: suspend
            ? (menuOnly ? 'Their online menu goes offline until you resume.' : 'Their shop stops sending data to the cloud and their online menu goes offline. It keeps selling, and sends what it saved when you resume.')
            : (menuOnly ? 'Their online menu opens again.' : 'Their shop sends data again, and their online menu opens again.'),
        yes: suspend ? 'Suspend' : 'Resume',
        danger: suspend)) {
      return;
    }
    if (context.mounted) await act(context, () => api.setSuspended(c.id, suspend), done: suspend ? 'Online suspended' : 'Online resumed');
  }

  @override
  Widget build(BuildContext context) {
    return ClientPage<void>(
      title: 'Online subscription',
      clientId: clientId,
      clientName: clientName,
      load: noMore,
      body: (context, c, _) {
          final sub = c.subscription;
          final (tone, label) = planPill(c.state);
          return PageList(bottomPadding: 24, children: [
            SectionCard(
              title: 'Online',
              trailing: Pill(label, tone: tone, dot: true),
              children: [
                if (sub == null)
                  MutedText(c.type == ClientType.menu ? 'No Online time yet: their online menu is offline. Set the last day they paid for.' : 'No Online time yet: their shop cannot send data and their online menu is offline.')
                else ...[
                  Text.rich(TextSpan(children: [
                    const TextSpan(text: 'Ends ', style: TextStyle(fontSize: 22)),
                    TextSpan(text: formatDay(sub.expiresAt), style: const TextStyle(fontSize: 22, fontWeight: FontWeight.w800)),
                  ])),
                  const SizedBox(height: 2),
                  MutedText([
                    until(sub.expiresAt),
                    if (c.state == PlanState.grace) 'grace week until ${formatDay(sub.graceEndsAt)}',
                    if (c.state == PlanState.expired) 'their online menu is offline',
                    if (sub.suspended) 'suspended: nothing is sent and the menu is offline',
                  ].join(' · ')),
                ],
                const SizedBox(height: 16),
                FilledButton.icon(
                  onPressed: () => changeEndDate(context, c),
                  icon: const Icon(Icons.event, size: 18),
                  label: Text(sub == null ? 'Set the end date' : 'Change the end date'),
                ),
                const SizedBox(height: 8),
                const MutedText('The last day they paid for, any day. Online runs to the end of it, then a grace week. It covers the cloud copy, the phone app and the online menu together.', size: 13),
                if (sub != null) ...[
                  const SizedBox(height: 14),
                  OutlinedButton.icon(
                    style: sub.suspended ? null : OutlinedButton.styleFrom(foregroundColor: Tokens.bad),
                    onPressed: () => _suspend(context, c, !sub.suspended),
                    icon: Icon(sub.suspended ? Icons.play_arrow : Icons.pause, size: 18),
                    label: Text(sub.suspended ? 'Resume Online' : 'Suspend Online'),
                  ),
                ],
              ],
            ),
            SectionCard(children: [
              HubRow(
                icon: Icons.restaurant_menu,
                color: c.menuLive ? null : Tokens.bad,
                title: 'Online menu',
                status: c.menuLive ? 'Online covers it' : 'Offline until Online runs again',
                onTap: () => openPage<void>(context, ClientMenuScreen(clientId: c.id, clientName: c.name)),
              ),
              HubRow(icon: Icons.payments_outlined, title: 'Record a payment', onTap: () => recordPayment(context, c, purpose: c.type == ClientType.menu ? 'Online menu' : 'Online subscription')),
            ]),
          ]);
      },
    );
  }
}

/// The client's branches, each a shop with its own Coduo POS database.
class ClientBranchesScreen extends StatelessWidget {
  const ClientBranchesScreen({super.key, required this.clientId, this.clientName});
  final int clientId;
  final String? clientName;

  Future<void> _add(BuildContext context, ClientDetail c) async {
    final next = c.sites.fold(0, (n, s) => s.number > n ? s.number : n) + 1;
    final result = await showGlassDialog<(String, String)>(context, (_) => BranchDialog(next: next));
    if (result == null || !context.mounted) return;
    final api = context.read<Session>().api;
    NewSite? added;
    if (!await act(context, () async => added = await api.addSite(c.id, result.$1, machineId: result.$2), done: 'Branch added')) return;
    if (added?.link case final link? when context.mounted) await showConnectionLink(context, c.name, link);
    if (added != null && context.mounted) await openPage<void>(context, SiteScreen(siteId: added!.detail.site.id, clientName: c.name));
  }

  @override
  Widget build(BuildContext context) {
    return ClientPage<void>(
      title: 'Branches',
      clientId: clientId,
      clientName: clientName,
      load: noMore,
      action: ('Add a branch', Icons.add, _add),
      body: (context, c, _) => PageList(children: [
        const MutedText('One branch for each shop that has its own Coduo POS database. Extra PCs in the same shop do not need one.', size: 13),
        if (c.sites.isEmpty) const EmptyState(icon: Icons.store_mall_directory_outlined, title: 'No branch yet', message: 'Add the first one, then send its connection link.'),
        for (final s in c.sites) _BranchCard(s, several: c.sites.length > 1, onTap: () => openPage<void>(context, SiteScreen(siteId: s.id, clientName: c.name))),
      ]),
    );
  }
}

class _BranchCard extends StatelessWidget {
  const _BranchCard(this.s, {required this.several, required this.onTap});
  final Site s;
  final bool several;
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) => Glass(
        radius: 18,
        padding: const EdgeInsets.fromLTRB(16, 14, 12, 14),
        onTap: onTap,
        child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
          Row(children: [
            Expanded(child: Text(s.name, maxLines: 1, overflow: TextOverflow.ellipsis, style: TextStyle(fontSize: 16.5, fontWeight: FontWeight.w600, color: Tokens.hi))),
            if (s.isDisabled) const Padding(padding: EdgeInsetsDirectional.only(end: 6), child: Pill('disabled', tone: Tone.bad)),
            Pill(s.connectionLabel, tone: connectionTone(s.connection)),
            Icon(Icons.chevron_right, color: Tokens.muted, size: 20),
          ]),
          const SizedBox(height: 4),
          Text(
            [if (several) s.numberLabel, s.lastSeenAt == null ? 'Never in contact' : 'Last contact ${ago(s.lastSeenAt)}'].join(' · '),
            style: TextStyle(color: Tokens.muted, fontSize: 13.5),
          ),
          if (s.shopPlan != null)
            Text(
              [s.shopPlan!, if (s.seats != null) plural(s.seats!, 'PC'), if (s.licenseUntil != null) 'renews ${formatDay(s.licenseUntil)}'].join(' · '),
              style: TextStyle(color: Tokens.muted, fontSize: 13.5),
            ),
          if (s.machineId != null) Text(s.machineId!, style: monoCaps(size: 11.5, color: Tokens.muted, spacing: .4)),
          const SizedBox(height: 10),
          PulseStrip(s.pulse, height: 16),
        ]),
      );
}

/// The POS licence keys of one client: those in force, then the ones a newer key replaced.
class ClientLicencesScreen extends StatelessWidget {
  const ClientLicencesScreen({super.key, required this.clientId, this.clientName});
  final int clientId;
  final String? clientName;

  @override
  Widget build(BuildContext context) {
    return ClientPage<List<Licence>>(
      title: 'Licences',
      clientId: clientId,
      clientName: clientName,
      load: (api) => api.clientLicences(clientId),
      action: ('Issue a key', Icons.key, (context, c) => openPage<bool>(context, IssueLicenceScreen(clientId: c.id, clientName: c.name))),
      body: (context, c, all) {
        final current = all.where((l) => l.status != 'Superseded').toList();
        final old = all.where((l) => l.status == 'Superseded').toList();
        Widget tile(Licence l) => LicenceTile(l, onTap: () => openPage<void>(context, LicenceScreen(licenceId: l.id)));
        return PageList(children: [
          if (all.isEmpty)
            EmptyState(
              icon: Icons.key_off_outlined,
              title: 'No licence on record',
              message: 'Issue their key, or record one you already gave them.',
              action: OutlinedButton(onPressed: () => openPage<bool>(context, RecordLicenceScreen(clientId: c.id, clientName: c.name)), child: const Text('Record a key')),
            ),
          if (current.isNotEmpty) SectionCard(title: 'On record', children: [for (final l in current) tile(l)]),
          if (old.isNotEmpty) SectionCard(title: 'Replaced by a newer key', children: [for (final l in old) tile(l)]),
        ]);
      },
    );
  }
}

/// Everything one client paid.
class ClientPaymentsScreen extends StatelessWidget {
  const ClientPaymentsScreen({super.key, required this.clientId, this.clientName});
  final int clientId;
  final String? clientName;

  @override
  Widget build(BuildContext context) {
    return ClientPage<List<Payment>>(
      title: 'Payments',
      clientId: clientId,
      clientName: clientName,
      load: (api) => api.clientPayments(clientId),
      action: ('Record a payment', Icons.add, recordPayment),
      body: (context, c, payments) {
        return PageList(children: [
          if (payments.isEmpty)
            EmptyState(icon: Icons.payments_outlined, title: 'Nothing recorded yet', message: 'Record what ${c.name} pays, and it is in Finance too.')
          else ...[
            TileRow(StatTile(label: 'In all', amount: c.paymentsTotal, color: Tokens.ok), StatTile(label: 'Last 12 months', amount: c.paymentsLast12Months)),
            SectionCard(title: plural(payments.length, 'payment'), children: [
              for (final p in payments)
                ListTile(
                  contentPadding: EdgeInsets.zero,
                  title: Text(p.purpose, style: const TextStyle(fontWeight: FontWeight.w600)),
                  subtitle: Text([formatDay(p.date), p.method, ?p.reference, ?p.note].join(' · ')),
                  trailing: Text(context.money(p.amount), style: const TextStyle(fontWeight: FontWeight.w700, fontSize: 15)),
                  onTap: () => openPage<bool>(context, PaymentFormScreen(paymentId: p.id, clientName: c.name)),
                ),
            ]),
          ],
        ]);
      },
    );
  }
}

/// What happened with this client, the latest first.
class ClientHistoryScreen extends StatelessWidget {
  const ClientHistoryScreen({super.key, required this.clientId, this.clientName});
  final int clientId;
  final String? clientName;

  @override
  Widget build(BuildContext context) {
    return ClientPage<List<ClientEvent>>(
        title: 'History',
        clientId: clientId,
        clientName: clientName,
        load: (api) => api.events(clientId, take: 100),
        body: (context, c, events) => events.isEmpty
            ? ListView(children: const [EmptyState(icon: Icons.history, title: 'Nothing yet')])
            : ListView.builder(
                physics: const AlwaysScrollableScrollPhysics(),
                padding: const EdgeInsets.fromLTRB(20, 8, 20, 32),
                itemCount: events.length,
                itemBuilder: (context, i) => Padding(
                  padding: const EdgeInsets.symmetric(vertical: 7),
                  child: Row(crossAxisAlignment: CrossAxisAlignment.start, children: [
                    SizedBox(width: 96, child: Text(formatDay(events[i].at), style: TextStyle(color: Tokens.muted, fontSize: 13))),
                    Expanded(child: Text(events[i].text, style: const TextStyle(fontSize: 14, height: 1.4))),
                  ]),
                ),
              ),
    );
  }
}
