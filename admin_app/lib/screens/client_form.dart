import 'package:flutter/material.dart';
import 'package:provider/provider.dart';

import '../api/admin_api.dart';
import '../api/models.dart';
import '../state/session.dart';
import '../theme.dart';
import '../util/format.dart';
import '../widgets/common.dart';
import '../widgets/console.dart' show OuterShadow;
import 'site_screen.dart' show showConnectionLink;

/// "New client": what they bought decides what comes next (a branch link, a licence key, or a phone login for the menu).
class NewClientScreen extends StatefulWidget {
  const NewClientScreen({super.key, this.from});

  /// The demo request this client comes from: its number and what they wrote are filled in.
  final DemoRequest? from;

  @override
  State<NewClientScreen> createState() => _NewClientScreenState();
}

class _NewClientScreenState extends State<NewClientScreen> {
  final _name = TextEditingController();
  late final _phone = TextEditingController(text: widget.from?.phone);
  final _email = TextEditingController();
  late final _notes = TextEditingController(text: _asked);
  ClientType _type = ClientType.online;
  /// The last day of Online they paid for; null is none yet (not allowed for the menu, which is offline without paid time).
  DateTime? _until;
  bool _busy = false;
  String? _error;

  String? get _asked {
    final d = widget.from;
    if (d == null) return null;
    final about = [d.business, ?d.plan, ?d.name].where((x) => x.trim().isNotEmpty).join(', ');
    return 'Asked for a demo on ${formatDay(d.createdAt)}${about.isEmpty ? '' : ': $about'}';
  }

  @override
  void dispose() {
    for (final c in [_name, _phone, _email, _notes]) {
      c.dispose();
    }
    super.dispose();
  }

  void _pickType(ClientType type) => setState(() {
    _type = type;
    // The menu is usually sold by the year: suggest a year from today when no day was picked yet. Any day can be picked instead.
    if (type == ClientType.menu) _until ??= addMonths(dayOf(DateTime.now()), 12);
  });

  Future<void> _pickUntil() async {
    final today = dayOf(DateTime.now());
    final picked = await showDatePicker(
      context: context,
      helpText: 'LAST DAY OF ONLINE',
      initialDate: _until ?? addMonths(today, 1),
      firstDate: today,
      lastDate: addMonths(today, 60),
    );
    if (picked != null) setState(() => _until = dayOf(picked));
  }

  Future<void> _save() async {
    if (_name.text.trim().isEmpty) {
      setState(() => _error = "Enter the shop's name.");
      return;
    }
    setState(() {
      _busy = true;
      _error = null;
    });
    try {
      final created = await context.read<Session>().api.createClient(
        name: _name.text.trim(),
        phone: _phone.text.trim(),
        email: _email.text.trim(),
        notes: _notes.text.trim(),
        type: _type,
        until: _type == ClientType.pos ? null : _until,
      );
      if (!mounted) return;
      if (created.link != null) {
        await showConnectionLink(context, created.client.name, LinkResult(url: created.link!, expiresAt: created.linkExpiresAt), note: 'Their first branch is ready.');
      }
      if (mounted) Navigator.pop(context, created.client.id);
    } on ApiException catch (e) {
      if (mounted) setState(() => _error = e.message);
    } on OfflineException catch (e) {
      if (mounted) setState(() => _error = '$e');
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    final today = dayOf(DateTime.now());
    return Scaffold(
      appBar: AppBar(title: const Text('New client')),
      body: ListView(
        padding: const EdgeInsets.all(16),
        children: [
          TextField(
            controller: _name,
            decoration: const InputDecoration(labelText: 'Shop name'),
            textCapitalization: TextCapitalization.words,
          ),
          const SizedBox(height: 12),
          TextField(
            controller: _phone,
            decoration: const InputDecoration(labelText: 'Phone (optional)'),
            keyboardType: TextInputType.phone,
          ),
          const SizedBox(height: 12),
          TextField(
            controller: _email,
            decoration: const InputDecoration(labelText: 'Email (optional)'),
            keyboardType: TextInputType.emailAddress,
          ),
          const SizedBox(height: 12),
          TextField(
            controller: _notes,
            decoration: const InputDecoration(labelText: 'Notes (optional)'),
            maxLines: 3,
            minLines: 1,
          ),
          const SizedBox(height: 20),
          Text(
            'What they bought',
            style: TextStyle(fontWeight: FontWeight.w700, color: Tokens.ink2),
          ),
          const SizedBox(height: 8),
          RadioGroup<ClientType>(
            groupValue: _type,
            onChanged: (t) => _pickType(t!),
            child: Column(
              children: [
                for (final t in ClientType.values)
                  Padding(
                    padding: const EdgeInsets.only(bottom: 8),
                    // The glow is painted outside the card only: under its see-through fill it would show as a block.
                    child: CustomPaint(
                      painter: OuterShadow(14, _type == t ? [BoxShadow(color: Tokens.accent.withAlpha(0x66), blurRadius: 28, spreadRadius: -10)] : const []),
                      child: AnimatedContainer(
                        duration: const Duration(milliseconds: 300),
                        curve: Tokens.ease,
                        decoration: BoxDecoration(
                          borderRadius: BorderRadius.circular(14),
                          color: _type == t ? null : Tokens.noneBg,
                          gradient: _type == t
                              ? LinearGradient(
                                  begin: Alignment.topCenter,
                                  end: Alignment.bottomCenter,
                                  colors: [Tokens.accent.withAlpha(0x24), Tokens.navy.withAlpha(0x14)],
                                )
                              : null,
                          border: Border.all(color: _type == t ? Tokens.accent : Tokens.line, width: _type == t ? 1.5 : 1),
                        ),
                        child: Material(
                          type: MaterialType.transparency,
                          child: RadioListTile<ClientType>(
                            value: t,
                            shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(14)),
                            title: Text(
                              t.label,
                              style: TextStyle(fontWeight: FontWeight.w600, color: Tokens.hi),
                            ),
                            subtitle: Text(t.help),
                          ),
                        ),
                      ),
                    ),
                  ),
              ],
            ),
          ),
          if (_type != ClientType.pos) ...[
            const SizedBox(height: 12),
            InkWell(
              borderRadius: BorderRadius.circular(12),
              onTap: _pickUntil,
              child: InputDecorator(
                decoration: InputDecoration(
                  labelText: 'Online ends on',
                  helperText: _until == null ? null : (_until == today ? 'ends today' : '${span(today, _until!)} from today'),
                  suffixIcon: _until != null && _type != ClientType.menu
                      ? IconButton(tooltip: 'None yet', icon: const Icon(Icons.close, size: 18), onPressed: () => setState(() => _until = null))
                      : const Icon(Icons.calendar_today, size: 18),
                ),
                child: Text(_until == null ? 'None yet: tap to pick the last day they paid for' : formatDay(_until)),
              ),
            ),
            const SizedBox(height: 8),
            MutedText(
              'One Online subscription covers the cloud copy, the phone app and the online menu. It runs to the end of that day, then a '
              'grace week; after that all of it stops, the menu included, until you set a later day. '
              '${_type == ClientType.menu ? 'The menu needs a day: without paid time it is offline.' : 'With no day picked, nothing works yet.'}',
              size: 13,
            ),
          ],
          if (_error != null) ...[
            const SizedBox(height: 14),
            Text(
              _error!,
              style: TextStyle(color: Tokens.bad, fontWeight: FontWeight.w600),
            ),
          ],
          const SizedBox(height: 20),
          FilledButton(onPressed: _busy ? null : _save, child: Text(_busy ? 'Creating...' : 'Create client')),
        ],
      ),
    );
  }
}

/// Name, phone, email and notes of an existing client.
class EditClientScreen extends StatefulWidget {
  const EditClientScreen({super.key, required this.client});
  final ClientDetail client;

  @override
  State<EditClientScreen> createState() => _EditClientScreenState();
}

class _EditClientScreenState extends State<EditClientScreen> {
  late final _name = TextEditingController(text: widget.client.name);
  late final _phone = TextEditingController(text: widget.client.phone);
  late final _email = TextEditingController(text: widget.client.email);
  late final _notes = TextEditingController(text: widget.client.notes);
  bool _busy = false;

  @override
  void dispose() {
    for (final c in [_name, _phone, _email, _notes]) {
      c.dispose();
    }
    super.dispose();
  }

  Future<void> _save() async {
    setState(() => _busy = true);
    final ok = await act(
      context,
      () => context.read<Session>().api.updateClient(
        widget.client.id,
        name: _name.text.trim(),
        phone: _phone.text.trim(),
        email: _email.text.trim(),
        notes: _notes.text.trim(),
      ),
      done: 'Saved',
    );
    if (!mounted) return;
    setState(() => _busy = false);
    if (ok) Navigator.pop(context, true);
  }

  @override
  Widget build(BuildContext context) {
    return Scaffold(
      appBar: AppBar(title: const Text('Edit details')),
      body: ListView(
        padding: const EdgeInsets.all(16),
        children: [
          TextField(
            controller: _name,
            decoration: const InputDecoration(labelText: 'Shop name'),
          ),
          const SizedBox(height: 12),
          TextField(
            controller: _phone,
            decoration: const InputDecoration(labelText: 'Phone'),
            keyboardType: TextInputType.phone,
          ),
          const SizedBox(height: 12),
          TextField(
            controller: _email,
            decoration: const InputDecoration(labelText: 'Email'),
            keyboardType: TextInputType.emailAddress,
          ),
          const SizedBox(height: 12),
          TextField(
            controller: _notes,
            decoration: const InputDecoration(labelText: 'Notes'),
            maxLines: 4,
            minLines: 2,
          ),
          const SizedBox(height: 20),
          FilledButton(onPressed: _busy ? null : _save, child: const Text('Save changes')),
        ],
      ),
    );
  }
}
