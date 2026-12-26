import 'package:flutter/material.dart';
import 'package:provider/provider.dart';

import '../api/models.dart';
import '../state/session.dart';
import '../theme.dart';
import '../util/format.dart';
import '../widgets/common.dart';
import 'client_pages.dart';

const roles = [
  ('owner', 'Owner', 'Everything, including profit and the cash drawer'),
  ('manager', 'Manager', 'Sales, stock, customers and debts; can add and edit; no profit or cash drawer'),
  ('staff', 'Staff', 'Sales and stock only, nothing can be changed'),
];

String roleLabel(String role) => roles.firstWhere((r) => r.$1 == role, orElse: () => (role, role, '')).$2;

/// Shows the new password once, with the message the cloud made for the owner (it differs for an online-menu-only client).
Future<void> showHandOver(BuildContext context, LoginHandOver h) => showShownOnce(
      context,
      ShownOnce(
        title: 'Login ready: send it to the owner',
        text: h.message ?? 'Sign in with: ${h.login.signIn}\nPassword: ${h.password}',
        whatsAppUrl: h.whatsAppUrl,
        note: 'The password is shown only now. If it is lost, reset it and a new one is made.',
      ),
    );

/// Adds a phone login, then shows its password to send.
Future<void> addLogin(BuildContext context, ClientDetail client) async {
  final h = await openPage<LoginHandOver>(context, AddLoginScreen(client: client));
  if (h != null && context.mounted) await showHandOver(context, h);
}

/// Which branch a login sees. An online-menu-only client has none, and a client with one branch has nothing to choose.
String seesLabel(ClientDetail c, OwnerLogin l) {
  if (l.isAdmin) return 'Admin: every branch';
  if (l.siteId == null) return 'No branch yet';
  return c.sites.where((s) => s.id == l.siteId).firstOrNull?.name ?? 'A removed branch';
}

/// The client's phone logins: what the owner and their staff type in the owner app or on the owner website.
class ClientLoginsScreen extends StatelessWidget {
  const ClientLoginsScreen({super.key, required this.clientId, this.clientName});
  final int clientId;
  final String? clientName;

  /// One branch only, or admin: the client's phone is signed out, so it is asked first.
  Future<void> _setSees(BuildContext context, ClientDetail client, OwnerLogin login) async {
    final api = context.read<Session>().api;
    final pick = await pickAction(
      context,
      [
        for (final s in client.sites)
          if (login.isAdmin || s.id != login.siteId) (s.id, Icons.store_mall_directory_outlined, '${s.name} only', client.sites.length > 1 ? s.numberLabel : null),
        if (!login.isAdmin) ('admin', Icons.shield_outlined, 'Admin: every branch', 'Only when the owner asks for it'),
      ],
      title: 'What does ${login.signIn} see?',
    );
    if (pick == null || !context.mounted) return;
    final admin = pick == 'admin';
    final branch = client.sites.where((s) => s.id == pick).firstOrNull?.name;
    if (!await confirm(context,
        title: admin ? 'Make ${login.signIn} an admin?' : 'Only $branch for ${login.signIn}?',
        message: admin
            ? 'They will see every branch and the total, after typing each branch\'s recovery code once on their phone or the owner website. Do this only when the owner asks. Their phone is signed out.'
            : 'They will see that branch only, and nothing of the others, not even their names. Their phone is signed out.',
        yes: admin ? 'Make admin' : 'Change')) {
      return;
    }
    if (!context.mounted) return;
    await act(context, () => api.updateLogin(client.id, login.id, isAdmin: admin, siteId: admin ? null : pick), done: admin ? 'Now an admin' : 'Branch changed');
  }

  Future<void> _actions(BuildContext context, ClientDetail client, OwnerLogin login) async {
    final api = context.read<Session>().api;
    final action = await showModalBottomSheet<String>(
      context: context,
      showDragHandle: true,
      isScrollControlled: true,
      builder: (context) => SafeArea(
        child: SingleChildScrollView(
          child: Column(mainAxisSize: MainAxisSize.min, children: [
          ListTile(
            title: Text(login.signIn, style: const TextStyle(fontWeight: FontWeight.w700)),
            subtitle: Text([roleLabel(login.role), if (client.sites.isNotEmpty) seesLabel(client, login)].join(' · ')),
          ),
          const Divider(),
          if (client.sites.length > 1 || (client.sites.isNotEmpty && (login.isAdmin || login.siteId == null)))
            ListTile(
              leading: const Icon(Icons.store_mall_directory_outlined),
              title: const Text('Change which branch they see'),
              subtitle: Text('Now: ${seesLabel(client, login)}'),
              onTap: () => Navigator.pop(context, 'sees'),
            ),
          for (final (code, label, help) in roles)
            if (code != login.role)
              ListTile(leading: const Icon(Icons.badge_outlined), title: Text('Make $label'), subtitle: Text(help), onTap: () => Navigator.pop(context, 'role:$code')),
          ListTile(leading: const Icon(Icons.password), title: const Text('Reset password'), onTap: () => Navigator.pop(context, 'reset')),
          ListTile(
            leading: Icon(login.isActive ? Icons.block : Icons.check_circle_outline),
            title: Text(login.isActive ? 'Disable' : 'Enable'),
            onTap: () => Navigator.pop(context, 'toggle'),
          ),
          ListTile(
            leading: Icon(Icons.delete_outline, color: Tokens.bad),
            title: Text('Remove', style: TextStyle(color: Tokens.bad)),
            onTap: () => Navigator.pop(context, 'remove'),
          ),
          ]),
        ),
      ),
    );
    if (action == null || !context.mounted) return;

    if (action == 'sees') {
      await _setSees(context, client, login);
    } else if (action.startsWith('role:')) {
      final role = action.substring(5);
      if (!await confirm(context,
          title: 'Change what this login can do?',
          message: 'Their phone is signed out so the new limits apply straight away. They sign in again with the same password.',
          yes: 'Make ${roleLabel(role)}')) {
        return;
      }
      if (context.mounted) await act(context, () => api.updateLogin(client.id, login.id, role: role), done: 'Role updated');
    } else if (action == 'reset') {
      if (!await confirm(context, title: 'Reset this password?', message: 'A new password is made and the old one stops working. Their phone is signed out.', yes: 'Reset')) return;
      if (!context.mounted) return;
      LoginHandOver? h;
      if (await act(context, () async => h = await api.resetPassword(client.id, login.id)) && context.mounted && h != null) await showHandOver(context, h!);
    } else if (action == 'toggle') {
      final off = login.isActive;
      if (!await confirm(context,
          title: off ? 'Disable this login?' : 'Enable this login?',
          message: off ? 'They can no longer sign in, and their phone is signed out. The shop is not affected.' : 'They can sign in again.',
          yes: off ? 'Disable' : 'Enable',
          danger: off)) {
        return;
      }
      if (context.mounted) await act(context, () => api.updateLogin(client.id, login.id, isActive: !off), done: off ? 'Login disabled' : 'Login enabled');
    } else if (action == 'remove') {
      if (!await confirm(context,
          title: 'Remove ${login.signIn}?',
          message: '${login.signIn} is signed out and can no longer sign in. The shop\'s data is not touched.',
          yes: 'Remove login',
          danger: true)) {
        return;
      }
      if (context.mounted) await act(context, () => api.removeLogin(client.id, login.id), done: 'Login removed');
    }
  }

  @override
  Widget build(BuildContext context) {
    return ClientPage<void>(
      title: 'Phone logins',
      clientId: clientId,
      clientName: clientName,
      load: noMore,
      action: ('Add a login', Icons.person_add_alt, addLogin),
      body: (context, client, _) => PageList(children: [
        MutedText(
          client.type == ClientType.menu
              ? 'What the owner types on the owner website to edit their online menu. Staff cannot change the menu.'
              : 'What the owner types in the Coduo POS phone app or on the owner website. Sales, stock and debts also need the shop\'s recovery code, typed once on the phone.',
          size: 13,
        ),
        if (client.logins.isEmpty) const EmptyState(icon: Icons.phone_iphone, title: 'No phone login yet'),
        if (client.logins.isNotEmpty) SectionCard(children: [for (final l in client.logins)
          ListTile(
            contentPadding: EdgeInsets.zero,
            leading: CircleAvatar(
              backgroundColor: l.isActive ? Tokens.navyLight : Tokens.noneBg,
              foregroundColor: l.isActive ? Tokens.navy : Tokens.muted,
              child: Text((l.displayName?.isNotEmpty == true ? l.displayName! : l.signIn).characters.first.toUpperCase()),
            ),
            title: Text(l.signIn, style: const TextStyle(fontWeight: FontWeight.w600)),
            subtitle: Text([
              roleLabel(l.role),
              if (l.displayName?.isNotEmpty == true) l.displayName!,
              if (client.sites.length > 1 || l.isAdmin) seesLabel(client, l),
              l.lastSignInAt == null ? 'never signed in' : 'signed in ${ago(l.lastSignInAt)}',
            ].join(' · ')),
            trailing: l.isActive ? const Icon(Icons.more_vert) : const Pill('disabled'),
            onTap: () => _actions(context, client, l),
          )]),
      ]),
    );
  }
}

class AddLoginScreen extends StatefulWidget {
  const AddLoginScreen({super.key, required this.client});
  final ClientDetail client;

  @override
  State<AddLoginScreen> createState() => _AddLoginScreenState();
}

class _AddLoginScreenState extends State<AddLoginScreen> {
  final _signIn = TextEditingController();
  final _name = TextEditingController();
  final _password = TextEditingController();
  String _role = 'owner';

  /// The branch they see, or `admin`; picked by hand when the client has several.
  late String? _sees = widget.client.sites.length == 1 ? widget.client.sites.single.id : null;
  bool _busy = false;

  List<Site> get _sites => widget.client.type == ClientType.menu ? const [] : widget.client.sites;
  String? _error;

  @override
  void dispose() {
    _signIn.dispose();
    _name.dispose();
    _password.dispose();
    super.dispose();
  }

  Future<void> _save() async {
    if (_signIn.text.trim().isEmpty) {
      setState(() => _error = 'Enter the sign-in name: an email, a phone number or a username.');
      return;
    }
    if (_sites.isNotEmpty && _sees == null) {
      setState(() => _error = 'Pick which branch they see.');
      return;
    }
    setState(() {
      _busy = true;
      _error = null;
    });
    try {
      final h = await context.read<Session>().api.addLogin(widget.client.id,
          signIn: _signIn.text.trim(), displayName: _name.text.trim(), password: _password.text.isEmpty ? null : _password.text, role: _role,
          admin: _sites.isNotEmpty && _sees == 'admin', siteId: _sites.isEmpty || _sees == 'admin' ? null : _sees);
      if (mounted) Navigator.pop(context, h);
    } catch (e) {
      if (mounted) setState(() => _error = '$e');
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    return Scaffold(
      appBar: AppBar(title: PageTitle('Add a phone login', widget.client.name)),
      body: ListView(padding: const EdgeInsets.all(16), children: [
        TextField(
          controller: _signIn,
          autocorrect: false,
          decoration: const InputDecoration(labelText: 'Sign-in name', helperText: 'Email, phone number or username. A phone works with or without the country code.', helperMaxLines: 2),
        ),
        const SizedBox(height: 12),
        TextField(controller: _name, decoration: const InputDecoration(labelText: 'Name (shown in the app, optional)')),
        if (_sites.length > 1) ...[
          const SizedBox(height: 16),
          Text('Which branch do they see?', style: TextStyle(fontWeight: FontWeight.w700, color: Tokens.ink2)),
          RadioGroup<String>(
            groupValue: _sees,
            onChanged: (v) => setState(() => _sees = v),
            child: Column(children: [
              for (final s in _sites)
                RadioListTile<String>(contentPadding: EdgeInsets.zero, value: s.id, title: Text('${s.name} only'), subtitle: Text(s.numberLabel)),
              const RadioListTile<String>(
                contentPadding: EdgeInsets.zero,
                value: 'admin',
                title: Text('Admin: every branch'),
                subtitle: Text('Only when the owner asks. They type each branch\'s recovery code once.'),
              ),
            ]),
          ),
        ],
        const SizedBox(height: 16),
        Text('What can they do?', style: TextStyle(fontWeight: FontWeight.w700, color: Tokens.ink2)),
        RadioGroup<String>(
          groupValue: _role,
          onChanged: (r) => setState(() => _role = r!),
          child: Column(children: [
            for (final (code, label, help) in roles)
              RadioListTile<String>(contentPadding: EdgeInsets.zero, value: code, title: Text(label), subtitle: Text(help)),
          ]),
        ),
        const SizedBox(height: 8),
        TextField(
          controller: _password,
          autocorrect: false,
          decoration: const InputDecoration(labelText: 'Password (optional)', helperText: 'Leave empty to make a strong one. At least 8 characters.', helperMaxLines: 2),
        ),
        if (_error != null) ...[const SizedBox(height: 12), Text(_error!, style: TextStyle(color: Tokens.bad, fontWeight: FontWeight.w600))],
        const SizedBox(height: 20),
        FilledButton(onPressed: _busy ? null : _save, child: const Text('Add phone login')),
      ]),
    );
  }
}
