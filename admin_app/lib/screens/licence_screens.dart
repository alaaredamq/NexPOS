import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:provider/provider.dart';

import '../api/admin_api.dart';
import '../api/models.dart';
import '../state/session.dart';
import '../theme.dart';
import '../util/format.dart';
import '../widgets/common.dart';
import 'client_screen.dart';
import 'payment_forms.dart' show DayField;

/// One licence in a list: Machine ID, plan and kind, and where it stands.
class LicenceTile extends StatelessWidget {
  const LicenceTile(this.l, {super.key, this.onTap, this.showClient = false});
  final Licence l;
  final VoidCallback? onTap;
  final bool showClient;

  @override
  Widget build(BuildContext context) {
    return ListTile(
      contentPadding: EdgeInsets.zero,
      onTap: onTap,
      title: Text(showClient ? (l.clientName ?? '${l.customer} · not linked') : l.machineId,
          style: TextStyle(fontWeight: FontWeight.w600, fontFamily: showClient ? null : Tokens.mono, fontFamilyFallback: showClient ? null : Tokens.monoFallback, fontSize: showClient ? 15 : 13.5)),
      subtitle: Text([
        if (showClient) l.machineId,
        '${l.plan} · ${l.kind}${l.seats > 1 ? ' · ${l.seats} PCs' : ''}',
        '${l.timeLimited ? 'ends' : 'updates until'} ${formatDay(l.validUntil)}',
      ].join('\n')),
      isThreeLine: showClient,
      trailing: Pill(l.statusLabel, tone: licenceTone(l.status)),
    );
  }
}

/// Picks a client (or [none]) from the full list, with a search; null when nothing was picked.
Future<(int?, String?)?> pickClient(BuildContext context, {String none = 'No client'}) async {
  final api = context.read<Session>().api;
  var clients = const <ClientRow>[];
  if (!await act(context, () async => clients = await api.clients()) || !context.mounted) return null;
  return showModalBottomSheet<(int?, String?)>(
    context: context,
    isScrollControlled: true,
    showDragHandle: true,
    useSafeArea: true,
    builder: (context) => _ClientPicker(clients, none),
  );
}

class _ClientPicker extends StatefulWidget {
  const _ClientPicker(this.clients, this.none);
  final List<ClientRow> clients;
  final String none;

  @override
  State<_ClientPicker> createState() => _ClientPickerState();
}

class _ClientPickerState extends State<_ClientPicker> {
  String _search = '';

  @override
  Widget build(BuildContext context) {
    final q = _search.trim().toLowerCase();
    final shown = widget.clients.where((c) => q.isEmpty || c.name.toLowerCase().contains(q) || (c.phone ?? '').contains(q)).toList();
    return Padding(
      padding: EdgeInsets.only(bottom: MediaQuery.viewInsetsOf(context).bottom),
      child: SizedBox(
        height: MediaQuery.sizeOf(context).height * .7,
        child: Column(children: [
          Padding(padding: const EdgeInsets.fromLTRB(16, 0, 16, 8), child: SearchBox(hint: 'Search clients', onChanged: (v) => setState(() => _search = v))),
          Expanded(
            child: ListView(children: [
              if (q.isEmpty) ListTile(leading: const Icon(Icons.link_off), title: Text(widget.none), onTap: () => Navigator.pop(context, (null, null))),
              for (final c in shown)
                ListTile(
                  leading: const Icon(Icons.storefront_outlined),
                  title: Text(c.name),
                  subtitle: Text([c.type.label, ?c.phone].join(' · ')),
                  onTap: () => Navigator.pop(context, (c.id, c.name)),
                ),
              if (shown.isEmpty) const Padding(padding: EdgeInsets.all(20), child: MutedText('No client matches.')),
            ]),
          ),
        ]),
      ),
    );
  }
}

class LicenceScreen extends StatefulWidget {
  const LicenceScreen({super.key, required this.licenceId});
  final int licenceId;

  @override
  State<LicenceScreen> createState() => _LicenceScreenState();
}

class _LicenceScreenState extends State<LicenceScreen> {
  AdminApi get _api => context.read<Session>().api;

  Future<void> _link(Licence l) async {
    final picked = await pickClient(context);
    if (picked == null || !mounted) return;
    await act(context, () => _api.updateLicence(l.id, clientId: picked.$1, note: l.note), done: picked.$1 == null ? 'Unlinked' : 'Linked to ${picked.$2}');
  }

  Future<void> _note(Licence l) async {
    final controller = TextEditingController(text: l.note);
    final note = await showDialog<String>(
      context: context,
      builder: (context) => AlertDialog(
        title: const Text('Note'),
        content: TextField(controller: controller, autofocus: true, maxLines: 3, minLines: 1),
        actions: [
          TextButton(onPressed: () => Navigator.pop(context), child: const Text('Cancel')),
          FilledButton(onPressed: () => Navigator.pop(context, controller.text.trim()), child: const Text('Save')),
        ],
      ),
    );
    controller.dispose();
    if (note == null || !mounted) return;
    await act(context, () => _api.updateLicence(l.id, clientId: l.clientId, note: note), done: 'Saved');
  }

  Future<void> _delete(Licence l) async {
    if (!await confirm(context,
        title: 'Delete this record?',
        message: 'Only the record in the cloud goes. The key keeps working at the shop: offline keys cannot be revoked.',
        yes: 'Delete',
        danger: true)) {
      return;
    }
    if (mounted && await act(context, () => _api.deleteLicence(l.id), done: 'Record deleted') && mounted) Navigator.pop(context);
  }

  @override
  Widget build(BuildContext context) {
    return Scaffold(
      appBar: AppBar(title: const Text('Licence')),
      body: Loader<Licence>(
        load: (api) => api.licence(widget.licenceId),
        builder: (context, l, reload) => PageList(children: [
          SectionCard(
            title: '${l.plan} · ${l.kind}',
            trailing: Pill(l.statusLabel, tone: licenceTone(l.status), dot: true),
            children: [
              InfoRow('Client', l.clientName ?? 'not linked'),
              InfoRow('Name in the key', l.customer),
              InfoRow('Machine ID', l.machineId, mono: true),
              InfoRow('PCs', '${l.seats}'),
              InfoRow('Issued', formatDay(l.issuedOn)),
              InfoRow(l.timeLimited ? 'Ends' : 'Updates until', '${formatDay(l.validUntil)} · ${until(l.validUntil)}'),
              InfoRow('Serial', l.serial, mono: true),
              InfoRow('Came from', l.source),
              if (l.note != null) InfoRow('Note', l.note!),
            ],
          ),
          SectionCard(
            title: 'The key',
            children: [
              if (l.key == null)
                const MutedText('Only the details are known (imported, or seen at the shop PC). The key text was not kept.')
              else ...[
                Container(
                  padding: const EdgeInsets.all(12),
                  decoration: BoxDecoration(color: Tokens.canvas, borderRadius: BorderRadius.circular(10), border: Border.all(color: Tokens.line)),
                  child: SelectableText(l.key!, style: TextStyle(fontFamily: Tokens.mono, fontFamilyFallback: Tokens.monoFallback, fontSize: 12.5, color: Tokens.ink)),
                ),
                const SizedBox(height: 10),
                Row(children: [
                  Expanded(child: OutlinedButton.icon(onPressed: () => copyText(context, l.key!, done: 'Key copied'), icon: const Icon(Icons.copy, size: 18), label: const Text('Copy'))),
                  const SizedBox(width: 10),
                  Expanded(
                    child: FilledButton.icon(
                      onPressed: () => openUrl(context, 'https://wa.me/?text=${Uri.encodeComponent(licenceMessage(l))}'),
                      icon: const Icon(Icons.send, size: 18),
                      label: const Text('WhatsApp'),
                    ),
                  ),
                ]),
              ],
            ],
          ),
          SectionCard(padding: const EdgeInsets.fromLTRB(14, 8, 14, 8), children: [
            if (l.status != 'Superseded')
              HubRow(icon: Icons.autorenew, title: 'Renew', status: 'A new key for this PC, carrying on from this one', onTap: () => openPage<bool>(context, IssueLicenceScreen(renewId: l.id))),
            if (l.clientId != null)
              HubRow(icon: Icons.storefront_outlined, title: 'Open the client', status: l.clientName, onTap: () => openPage<void>(context, ClientScreen(clientId: l.clientId!))),
            HubRow(icon: Icons.link, title: l.clientId == null ? 'Link to a client' : 'Change the client', onTap: () => _link(l)),
            HubRow(icon: Icons.edit_note, title: l.note == null ? 'Add a note' : 'Change the note', onTap: () => _note(l)),
            if (l.source != 'Cloud') HubRow(icon: Icons.delete_outline, color: Tokens.bad, title: 'Delete this record', status: 'The key keeps working at the shop', onTap: () => _delete(l)),
          ]),
        ]),
      ),
    );
  }
}

/// What the customer is sent with their key: where to paste it, in English and Arabic.
String licenceMessage(Licence l) => 'Your Coduo POS licence key (${l.plan} ${l.kind.toLowerCase()}):\n${l.key}\n\n'
    'Open Coduo POS > License, paste the key and press Activate.\n'
    'افتح Coduo POS > الترخيص، الصق المفتاح واضغط تفعيل.';

/// Signs a new key on the server. The passphrase unlocks the signing key for this one key and is never kept.
class IssueLicenceScreen extends StatefulWidget {
  const IssueLicenceScreen({super.key, this.clientId, this.clientName, this.renewId});
  final int? clientId;
  final String? clientName;

  /// A licence to renew: same PC, client, plan, type and PCs, carrying on from its end.
  final int? renewId;

  @override
  State<IssueLicenceScreen> createState() => _IssueLicenceScreenState();
}

/// Whether a key for this PC is for a further branch of the client: another of their PCs has a key in force and got its first key
/// earlier. A renewal of the first branch therefore stays the first branch.
bool isFurtherBranch(List<Licence> keys, String machineId) {
  final pc = machineId.trim().toUpperCase();
  final firstKey = <String, int>{};
  for (final l in keys) {
    if (l.id < (firstKey[l.machineId] ?? l.id + 1)) firstKey[l.machineId] = l.id;
  }
  final mine = firstKey[pc];
  return keys.any((l) => l.machineId != pc && l.status != 'Superseded' && l.status != 'Expired' && l.kind != 'Trial' && (mine == null || firstKey[l.machineId]! < mine));
}

class _IssueLicenceScreenState extends State<IssueLicenceScreen> {
  final _machine = TextEditingController();
  final _customer = TextEditingController();
  final _note = TextEditingController();
  final _payment = TextEditingController();
  final _passphrase = TextEditingController();
  late int? _clientId = widget.clientId;
  late String? _clientName = widget.clientName;
  String _kind = 'full';
  String? _plan;
  int _seats = 1;
  late DateTime _until = _today.add(Duration(days: _usualDays('full')));

  /// The end day follows the type (its usual length) until it is picked by hand.
  bool _untilPicked = false;
  String _method = 'Cash';
  bool _busy = false;
  String? _error;

  /// What the form needs from the cloud; [_loadError] when it could not be had.
  Signer? _signer;
  Object? _loadError;
  Licence? _renewing;
  Prices? _prices;
  List<String> _methods = const ['Cash'];

  /// The client's PCs, to pick a Machine ID from: (ID, whose it is).
  List<(String, String)> _pcs = const [];
  List<Licence> _keys = const [];

  /// First or further branch when picked by hand; guessed from the keys until then.
  bool? _further;

  /// "Paid in full" keeps following the price until an amount is typed.
  bool _inFull = false;

  static const _kinds = [
    ('full', 'Full', 'Bought: never stops; the date ends its updates'),
    ('provisional', 'Provisional', 'Paid in instalments: stops at the date unless renewed'),
    ('trial', 'Trial', 'To try it: stops at the date'),
  ];

  /// The usual length of each type, only to suggest the end day: any day can be picked.
  static int _usualDays(String kind) => switch (kind) { 'provisional' => 45, 'trial' => 14, _ => 365 };

  DateTime get _today => dayOf(DateTime.now());

  @override
  void initState() {
    super.initState();
    _load();
  }

  @override
  void dispose() {
    for (final c in [_machine, _customer, _note, _payment, _passphrase]) {
      c.dispose();
    }
    super.dispose();
  }

  Future<void> _load() async {
    final api = context.read<Session>().api;
    setState(() => _loadError = null);
    try {
      final (signer, options) = await (api.signer(), api.financeOptions()).both;
      final renew = widget.renewId == null ? null : await api.licence(widget.renewId!);
      // Prices are only a help: a cloud from before them still issues keys.
      final prices = await api.prices().then<Prices?>((p) => p, onError: (_) => null);
      if (!mounted) return;
      setState(() {
        _methods = options.methods;
        _method = options.methods.isEmpty ? 'Cash' : options.methods.first;
        _prices = prices;
        if (renew != null) _fillFrom(renew);
        _signer = signer;
      });
      await _loadClient();
    } catch (e) {
      if (mounted) setState(() => _loadError = e);
    }
  }

  void _fillFrom(Licence l) {
    _renewing = l;
    _clientId = l.clientId;
    _clientName = l.clientName;
    _machine.text = l.machineId;
    if (l.clientId == null) _customer.text = l.customer;
    _plan = l.plan.toLowerCase();
    _kind = l.kind.toLowerCase();
    _seats = l.seats;
    _until = _suggestedEnd(_kind);
  }

  /// A renewal carries on from the old end when it has not passed yet, so paying early loses nothing.
  DateTime _suggestedEnd(String kind) {
    final old = _renewing?.validUntil;
    final from = old != null && old.isAfter(_today) ? dayOf(old) : _today;
    return DateTime(from.year, from.month, from.day + _usualDays(kind));
  }

  /// The client's PCs and keys: to pick the Machine ID, and to tell a first branch from a further one.
  Future<void> _loadClient() async {
    final id = _clientId;
    setState(() {
      _pcs = const [];
      _keys = const [];
      _further = null;
    });
    if (id == null) return;
    try {
      final api = context.read<Session>().api;
      final (client, keys) = await (api.client(id), api.clientLicences(id)).both;
      if (!mounted || _clientId != id) return;
      final pcs = <String, String>{for (final s in client.sites) if ((s.machineId ?? '').isNotEmpty) s.machineId!.toUpperCase(): s.name};
      for (final l in keys) {
        if (l.status != 'Superseded') pcs.putIfAbsent(l.machineId, () => 'has a ${l.plan} key');
      }
      setState(() {
        _keys = keys;
        _pcs = [for (final e in pcs.entries) (e.key, e.value)];
      });
    } catch (_) {/* only a help: the Machine ID can still be typed */}
  }

  bool get _isFurther => _further ?? isFurtherBranch(_keys, _machine.text);

  /// The plan's yearly price for this branch, without its extra PCs.
  double? get _branchPrice {
    final plan = switch (_plan) { 'basic' => _prices?.basic, 'pro' => _prices?.pro, _ => null };
    if (plan == null || _kind == 'trial') return null;
    return _isFurther ? plan.furtherBranch : plan.firstBranch;
  }

  double? get _price => _branchPrice == null ? null : _branchPrice! + (_seats - 1) * _prices!.extraPc;

  /// After anything that moves the price: the amount follows it while "Paid in full" is on.
  void _change(VoidCallback change) => setState(() {
        change();
        if (!_inFull) return;
        final price = _price;
        if (price == null) {
          _inFull = false;
        } else {
          _payment.text = price == price.roundToDouble() ? price.toStringAsFixed(0) : price.toStringAsFixed(2);
        }
      });

  Future<void> _pickClient() async {
    final picked = await pickClient(context);
    if (picked == null || !mounted) return;
    setState(() {
      _clientId = picked.$1;
      _clientName = picked.$2;
    });
    await _loadClient();
  }

  Future<void> _paste() async {
    final text = (await Clipboard.getData(Clipboard.kTextPlain))?.text ?? '';
    // Shops send it inside a message: take the ID out of it.
    final id = RegExp(r'[A-Z0-9]{5}(-[A-Z0-9]{5}){3}').firstMatch(text.toUpperCase())?.group(0);
    if (!mounted) return;
    if (id == null) {
      toast(context, 'No Machine ID in what you copied. It looks like XXXXX-XXXXX-XXXXX-XXXXX.');
    } else {
      _change(() => _machine.text = id);
    }
  }

  Future<void> _issue() async {
    final payment = parseAmount(_payment.text);
    final error = _machine.text.trim().isEmpty
        ? 'Enter the Machine ID from the shop PC\'s License page.'
        : _plan == null
            ? 'Pick the plan: Basic or Pro.'
            : _clientId == null && _customer.text.trim().isEmpty
                ? 'Pick the client, or type the name for the key.'
                : _passphrase.text.isEmpty
                    ? 'Enter the signing key\'s passphrase.'
                    : (_payment.text.trim().isNotEmpty && (payment == null || payment < 0))
                        ? 'The payment amount does not look right.'
                        : null;
    if (error != null) {
      setState(() => _error = error);
      return;
    }
    setState(() {
      _busy = true;
      _error = null;
    });
    try {
      final paid = payment == null || payment == 0 ? null : payment;
      final issued = await context.read<Session>().api.issueLicence(
            clientId: _clientId,
            machineId: _machine.text.trim().toUpperCase(),
            customer: _customer.text.trim().isEmpty ? null : _customer.text.trim(),
            kind: _kind,
            plan: _plan!,
            seats: _seats,
            until: _until,
            note: _note.text.trim().isEmpty ? null : _note.text.trim(),
            paymentAmount: paid,
            paymentMethod: paid == null ? null : _method,
            passphrase: _passphrase.text,
          );
      _passphrase.clear();
      if (!mounted) return;
      final l = issued.licence;
      await showShownOnce(
        context,
        ShownOnce(
          title: 'Key ready: send it to ${l.clientName ?? l.customer}',
          text: l.key ?? '',
          whatsAppUrl: issued.whatsAppUrl ?? 'https://wa.me/?text=${Uri.encodeComponent(licenceMessage(l))}',
          note: '${l.plan} · ${l.kind}${l.seats > 1 ? ' · ${l.seats} PCs' : ''} · ${l.timeLimited ? 'ends' : 'updates until'} ${formatDay(l.validUntil)}. '
              'They paste it in Coduo POS > License. It is also kept under Licences.',
        ),
      );
      if (mounted) Navigator.pop(context, true);
    } on ApiException catch (e) {
      if (mounted) setState(() => _error = e.message);
    } on OfflineException catch (e) {
      if (mounted) setState(() => _error = '$e');
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  Widget _title(String text) => Padding(
        padding: const EdgeInsets.only(top: 20, bottom: 8),
        child: Text(text, style: TextStyle(fontWeight: FontWeight.w700, color: Tokens.ink2)),
      );

  @override
  Widget build(BuildContext context) {
    final signer = _signer;
    final fixedClient = widget.clientId != null;
    return Scaffold(
      appBar: AppBar(title: PageTitle(widget.renewId == null ? 'Issue a key' : 'Renew a key', fixedClient || widget.renewId != null ? _clientName : null)),
      body: _loadError != null
          ? ListView(children: [
              EmptyState(
                icon: Icons.error_outline,
                title: 'Could not load this',
                message: '$_loadError',
                action: FilledButton.icon(onPressed: _load, icon: const Icon(Icons.refresh), label: const Text('Try again')),
              ),
            ])
          : signer == null
              ? const Center(child: CircularProgressIndicator())
              : !signer.ready
                  ? ListView(padding: const EdgeInsets.symmetric(horizontal: 8), children: [
                      EmptyState(
                        icon: Icons.key_off_outlined,
                        title: 'Keys cannot be issued here yet',
                        message: '${signer.message}\n\nIssue it in Coduo Studio on your PC: once Studio is connected to the cloud, the key is recorded here by itself.',
                        action: OutlinedButton(
                          onPressed: () => openPage<bool>(context, RecordLicenceScreen(clientId: _clientId, clientName: _clientName)),
                          child: const Text('Paste a key issued elsewhere'),
                        ),
                      ),
                    ])
                  : ListView(padding: const EdgeInsets.all(16), children: _form(context, fixedClient)),
    );
  }

  List<Widget> _form(BuildContext context, bool fixedClient) {
    final currency = context.read<Session>().currency;
    final price = _price;
    final full = _kind == 'full';
    return [
      if (!fixedClient)
        Card(
          child: ListTile(
            leading: const Icon(Icons.storefront_outlined),
            title: Text(_clientName ?? 'No client'),
            subtitle: Text(_clientId == null ? 'Tap to pick the client' : 'The licence is listed under this client'),
            trailing: const Icon(Icons.edit_outlined),
            onTap: _pickClient,
          ),
        ),
      if (_clientId == null) ...[
        const SizedBox(height: 12),
        TextField(controller: _customer, maxLength: 60, decoration: const InputDecoration(labelText: 'Name in the key', counterText: '')),
      ],
      const SizedBox(height: 12),
      TextField(
        controller: _machine,
        textCapitalization: TextCapitalization.characters,
        autocorrect: false,
        enableSuggestions: false,
        onChanged: (_) => _change(() {}),
        style: const TextStyle(fontFamily: Tokens.mono, fontFamilyFallback: Tokens.monoFallback),
        decoration: InputDecoration(
          labelText: 'Machine ID',
          hintText: 'XXXXX-XXXXX-XXXXX-XXXXX',
          helperText: 'Coduo POS > License on the shop PC',
          suffixIcon: IconButton(tooltip: 'Paste', onPressed: _paste, icon: const Icon(Icons.content_paste, size: 20)),
        ),
      ),
      if (_pcs.any((pc) => pc.$1 != _machine.text.trim().toUpperCase())) ...[
        const SizedBox(height: 10),
        Wrap(spacing: 8, runSpacing: 8, children: [
          for (final (id, whose) in _pcs)
            ChoiceChip(label: Text('$whose · ${id.split('-').first}...${id.split('-').last}'), selected: _machine.text.trim().toUpperCase() == id, onSelected: (_) => _change(() => _machine.text = id)),
        ]),
      ],
      _title('Plan'),
      SegmentedButton<String>(
        emptySelectionAllowed: true,
        showSelectedIcon: false,
        segments: const [ButtonSegment(value: 'basic', label: Text('Basic')), ButtonSegment(value: 'pro', label: Text('Pro'))],
        selected: {?_plan},
        onSelectionChanged: (s) => _change(() => _plan = s.isEmpty ? null : s.first),
      ),
      const SizedBox(height: 6),
      const MutedText('Basic: no inventory page, suppliers or purchases. Pro: everything.', size: 13),
      const SizedBox(height: 8),
      Row(children: [
        const Expanded(child: Text('PCs (the main PC and the extra ones)', style: TextStyle(fontWeight: FontWeight.w600))),
        IconButton(tooltip: 'One PC less', onPressed: _seats > 1 ? () => _change(() => _seats--) : null, icon: const Icon(Icons.remove_circle_outline)),
        Text('$_seats', style: const TextStyle(fontSize: 18, fontWeight: FontWeight.w800)),
        IconButton(tooltip: 'One PC more', onPressed: _seats < 255 ? () => _change(() => _seats++) : null, icon: const Icon(Icons.add_circle_outline)),
      ]),
      _title('Type'),
      RadioGroup<String>(
        groupValue: _kind,
        onChanged: (k) => _change(() {
          _kind = k!;
          if (!_untilPicked) _until = _suggestedEnd(_kind);
        }),
        child: Column(children: [
          for (final (code, label, help) in _kinds)
            RadioListTile<String>(contentPadding: EdgeInsets.zero, value: code, title: Text(label), subtitle: Text(help)),
        ]),
      ),
      const SizedBox(height: 8),
      DayField(
        label: full ? 'Updates until' : 'Ends on',
        value: _until,
        first: _today,
        last: DateTime(_today.year, _today.month, _today.day + 3650),
        helper: '${_until == _today ? 'Today' : '${span(_today, _until)} from today'}. '
            '${full ? 'The POS never stops; versions released after this day do not run on this key.' : 'The last day it sells; then a grace week, then the POS stops.'}',
        onChanged: (d) => setState(() {
          _until = dayOf(d);
          _untilPicked = true;
        }),
      ),
      if (price != null) ...[
        _title('Price'),
        Wrap(spacing: 8, children: [
          ChoiceChip(label: const Text('First branch'), selected: !_isFurther, onSelected: (_) => _change(() => _further = false)),
          ChoiceChip(label: const Text('Further branch'), selected: _isFurther, onSelected: (_) => _change(() => _further = true)),
        ]),
        const SizedBox(height: 10),
        Row(children: [
          Expanded(
            child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
              Text('${formatMoney(price, r'$')} a year', style: TextStyle(fontSize: 18, fontWeight: FontWeight.w600, color: Tokens.hi)),
              MutedText(
                '${_seats > 1 ? '${formatMoney(_branchPrice!, r'$')} + ${plural(_seats - 1, 'extra PC')} at ${formatMoney(_prices!.extraPc, r'$')}. ' : ''}'
                'Online is separate: ${formatMoney(_prices!.onlinePerBranch, r'$')} per branch.',
                size: 13,
              ),
            ]),
          ),
          if (currency == r'$') ...[
            const SizedBox(width: 10),
            OutlinedButton(onPressed: _inFull ? null : () => _change(() => _inFull = true), child: const Text('Paid in full')),
          ],
        ]),
      ],
      const SizedBox(height: 16),
      TextField(
        controller: _payment,
        keyboardType: const TextInputType.numberWithOptions(decimal: true),
        decoration: InputDecoration(labelText: 'Paid now (optional, $currency)', helperText: 'Also recorded in Finance as "POS licence"'),
        onChanged: (_) => setState(() => _inFull = false),
      ),
      if (_payment.text.trim().isNotEmpty) ...[
        const SizedBox(height: 10),
        Wrap(spacing: 8, runSpacing: 8, children: [
          for (final m in _methods) ChoiceChip(label: Text(m), selected: _method == m, onSelected: (_) => setState(() => _method = m)),
        ]),
      ],
      const SizedBox(height: 12),
      TextField(controller: _note, maxLength: 500, decoration: const InputDecoration(labelText: 'Note (optional)', counterText: '')),
      const SizedBox(height: 16),
      TextField(
        controller: _passphrase,
        obscureText: true,
        autocorrect: false,
        enableSuggestions: false,
        decoration: const InputDecoration(
          labelText: 'Signing key passphrase',
          prefixIcon: Icon(Icons.lock_outline),
          helperText: 'Used for this one key and never kept. Five wrong tries lock issuing for 15 minutes.',
          helperMaxLines: 2,
        ),
      ),
      if (_error != null) ...[const SizedBox(height: 12), Text(_error!, style: TextStyle(color: Tokens.bad, fontWeight: FontWeight.w600))],
      const SizedBox(height: 20),
      FilledButton.icon(onPressed: _busy ? null : _issue, icon: const Icon(Icons.key), label: Text(_busy ? 'Signing...' : 'Issue the key')),
    ];
  }
}

/// Records a key issued somewhere else (the cloud checks its signature).
class RecordLicenceScreen extends StatefulWidget {
  const RecordLicenceScreen({super.key, this.clientId, this.clientName});
  final int? clientId;
  final String? clientName;

  @override
  State<RecordLicenceScreen> createState() => _RecordLicenceScreenState();
}

class _RecordLicenceScreenState extends State<RecordLicenceScreen> {
  final _key = TextEditingController();
  late int? _clientId = widget.clientId;
  late String? _clientName = widget.clientName;
  bool _busy = false;
  String? _error;

  @override
  void dispose() {
    _key.dispose();
    super.dispose();
  }

  Future<void> _save() async {
    if (!_key.text.trim().startsWith('NXL1-')) {
      setState(() => _error = 'Paste the whole key: it starts with NXL1-.');
      return;
    }
    setState(() {
      _busy = true;
      _error = null;
    });
    try {
      await context.read<Session>().api.recordLicence(_key.text.trim(), clientId: _clientId);
      if (!mounted) return;
      toast(context, 'Key recorded');
      Navigator.pop(context, true);
    } catch (e) {
      if (mounted) setState(() => _error = '$e');
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    return Scaffold(
      appBar: AppBar(title: const Text('Record a key')),
      body: ListView(padding: const EdgeInsets.all(16), children: [
        const MutedText('For a key issued before Coduo Studio was connected to the cloud. Its signature is checked; a key the shops would refuse is refused here too.'),
        const SizedBox(height: 16),
        TextField(controller: _key, maxLines: 5, minLines: 3, autocorrect: false, decoration: const InputDecoration(labelText: 'Licence key', hintText: 'NXL1-...')),
        const SizedBox(height: 12),
        Card(
          child: ListTile(
            leading: const Icon(Icons.storefront_outlined),
            title: Text(_clientName ?? 'Find the client by itself'),
            subtitle: Text(_clientId == null ? 'By the Machine ID, or the name in the key' : 'The licence is listed under this client'),
            trailing: const Icon(Icons.edit_outlined),
            onTap: () async {
              final picked = await pickClient(context, none: 'Find the client by itself');
              if (picked != null && mounted) {
                setState(() {
                  _clientId = picked.$1;
                  _clientName = picked.$2;
                });
              }
            },
          ),
        ),
        if (_error != null) ...[const SizedBox(height: 12), Text(_error!, style: TextStyle(color: Tokens.bad, fontWeight: FontWeight.w600))],
        const SizedBox(height: 20),
        FilledButton(onPressed: _busy ? null : _save, child: const Text('Record key')),
      ]),
    );
  }
}
