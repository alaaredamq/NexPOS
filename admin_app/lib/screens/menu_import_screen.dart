// Filling a shop's online menu from Excel, in three steps on one page:
//   1. save the template, fill it, choose the filled file (the cloud reads and checks it; nothing is saved),
//   2. review: every item by section, each one editable or removable (the cloud checks the list again after every change),
//   3. confirm, and only then are the items added.
import 'package:flutter/material.dart';
import 'package:provider/provider.dart';

import '../api/admin_api.dart';
import '../api/models.dart';
import '../state/session.dart';
import '../theme.dart';
import '../util/files.dart';
import '../util/format.dart';
import '../widgets/common.dart';
import '../widgets/console.dart';

class MenuImportScreen extends StatefulWidget {
  const MenuImportScreen({super.key, required this.clientId, required this.clientName, required this.editorUrl});
  final int clientId;
  final String clientName;
  final String editorUrl;

  @override
  State<MenuImportScreen> createState() => _MenuImportScreenState();
}

class _MenuImportScreenState extends State<MenuImportScreen> {
  /// What the cloud said about the list; null until a file is read.
  MenuImportResult? _review;

  /// Set once the items are on the menu.
  MenuImportResult? _done;
  bool _onlyProblems = false;
  bool _busy = false;
  bool _savingTemplate = false;

  /// Why a file was refused.
  String? _refused;

  AdminApi get _api => context.read<Session>().api;
  List<MenuImportRow> get _rows => [for (final i in _review?.items ?? const <MenuImportItem>[]) i.line];

  Future<void> _template() async {
    setState(() => _savingTemplate = true);
    await act(context, () async {
      final file = await _api.menuTemplate(widget.clientId);
      final saved = await Files.save(file.name, file.bytes, 'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet');
      if (saved && mounted) toast(context, 'Template saved. Fill it, then choose it here.');
    });
    if (mounted) setState(() => _savingTemplate = false);
  }

  Future<void> _choose() async {
    PickedFile? file;
    if (!await act(context, () async => file = await Files.pick(const ['xlsx'])) || file == null || !mounted) return;
    if (!file!.name.toLowerCase().endsWith('.xlsx')) {
      setState(() => _refused = 'Choose an Excel workbook (.xlsx). An old .xls or a .csv: open it in Excel and save it as .xlsx.');
      return;
    }
    setState(() {
      _busy = true;
      _refused = null;
    });
    try {
      final result = await _api.checkMenuFile(widget.clientId, file!.bytes);
      if (!mounted) return;
      setState(() {
        _review = result;
        _onlyProblems = false;
      });
    } on ApiException catch (e) {
      _refuse(e.message);
    } on OfflineException catch (e) {
      _refuse('$e');
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  void _refuse(String why) {
    if (mounted) setState(() => _refused = why);
  }

  /// After a correction or a removal the cloud checks the whole list again, so the totals and every line stay true.
  Future<bool> _recheck(List<MenuImportRow> rows) async {
    if (rows.isEmpty) {
      setState(() => _review = null);
      return true;
    }
    setState(() => _busy = true);
    final ok = await act(context, () async {
      final result = await _api.importMenuRows(widget.clientId, rows, apply: false);
      if (mounted) setState(() => _review = result);
    });
    if (mounted) setState(() => _busy = false);
    return ok;
  }

  Future<void> _edit(MenuImportItem item) async {
    final review = _review!;
    final sections = {...review.sections, for (final i in review.items) if (i.line.section.trim().isNotEmpty) i.line.section.trim()};
    final edited = await openPage<Object>(context, _EditItemScreen(item, types: review.orderTypes, sections: sections.toList()));
    if (edited == null || !mounted) return;
    final n = item.line.row;
    await _recheck(edited is MenuImportRow ? [for (final r in _rows) r.row == n ? edited : r] : [for (final r in _rows) if (r.row != n) r]);
    if (mounted && _review?.skipped == 0) setState(() => _onlyProblems = false);
  }

  Future<void> _add() async {
    final r = _review!;
    final parts = [
      plural(r.added, 'new item'),
      if (r.updated > 0) '${r.updated} updated',
      if (r.newSections.isNotEmpty) plural(r.newSections.length, 'new section'),
    ];
    if (!await confirm(context,
        title: "Add to ${widget.clientName}'s menu?",
        message: '${parts.join(', ')}.${r.skipped == 0 ? '' : ' ${plural(r.skipped, 'item')} with a problem ${r.skipped == 1 ? 'is' : 'are'} left out.'} They show on the menu at once if it is published.',
        yes: 'Add ${plural(r.toAdd, 'item')}')) {
      return;
    }
    if (!mounted) return;
    setState(() => _busy = true);
    await act(context, () async {
      final done = await _api.importMenuRows(widget.clientId, _rows, apply: true);
      if (mounted) setState(() => _done = done);
    });
    if (mounted) setState(() => _busy = false);
  }

  /// Leaving with a checked list loses the corrections made in it.
  Future<void> _leave() async {
    if (await confirm(context, title: 'Leave the import?', message: 'Nothing was added yet, and the corrections made here are lost.', yes: 'Leave', danger: true) && mounted) {
      Navigator.pop(context);
    }
  }

  @override
  Widget build(BuildContext context) {
    final review = _review, done = _done;
    final reviewing = review != null && done == null;
    return PopScope(
      canPop: !reviewing,
      onPopInvokedWithResult: (popped, _) {
        if (!popped) _leave();
      },
      child: Scaffold(
        appBar: AppBar(
          title: PageTitle(done != null ? 'Items added' : reviewing ? 'Review before adding' : 'Import from Excel', widget.clientName),
          actions: [if (reviewing) IconButton(tooltip: 'Another file', onPressed: _busy ? null : _choose, icon: const Icon(Icons.upload_file_outlined))],
          bottom: _busy ? const PreferredSize(preferredSize: Size.fromHeight(2), child: LinearProgressIndicator(minHeight: 2)) : null,
        ),
        body: done != null ? _doneView(done) : reviewing ? _reviewView(review) : _startView(),
        bottomNavigationBar: !reviewing
            ? null
            : SafeArea(
                minimum: const EdgeInsets.fromLTRB(16, 8, 16, 12),
                child: FilledButton(
                  onPressed: _busy || review.toAdd == 0 ? null : _add,
                  child: Text(_busy ? 'Checking...' : review.toAdd == 0 ? 'Nothing to add' : 'Add ${plural(review.toAdd, 'item')}'),
                ),
              ),
      ),
    );
  }

  Widget _startView() => PageList(bottomPadding: 24, children: [
        SectionCard(title: '1. Save the template', children: [
          const MutedText('An Excel file made for this menu: its sections are in a dropdown and each order type has its own price column. The Guide sheet shows an example.'),
          const SizedBox(height: 14),
          OutlinedButton.icon(
            onPressed: _savingTemplate ? null : _template,
            icon: const Icon(Icons.download_outlined, size: 18),
            label: Text(_savingTemplate ? 'Preparing...' : 'Save the template'),
          ),
        ]),
        SectionCard(title: '2. Choose the filled file', children: [
          const MutedText('You then see every item by section, can fix or remove any of them, and confirm. Nothing is added before that.'),
          const SizedBox(height: 14),
          FilledButton.icon(onPressed: _busy ? null : _choose, icon: const Icon(Icons.upload_file_outlined, size: 18), label: Text(_busy ? 'Reading...' : 'Choose the file')),
          if (_refused != null) ...[const SizedBox(height: 12), Text(_refused!, style: TextStyle(color: Tokens.bad, fontWeight: FontWeight.w600))],
        ]),
      ]);

  Widget _reviewView(MenuImportResult r) {
    // By section, in the order the file has them; items with no section last.
    final groups = <String, List<MenuImportItem>>{};
    for (final i in r.items) {
      groups.putIfAbsent(i.line.section.trim().toUpperCase(), () => []).add(i);
    }
    final none = groups.remove('');
    if (none != null) groups[''] = none;
    final fresh = {for (final s in r.newSections) s.trim().toUpperCase()};

    // One flat list, so a menu of hundreds of items scrolls smoothly.
    final lines = <Widget Function()>[];
    for (final e in groups.entries) {
      final items = _onlyProblems ? e.value.where((i) => i.problem).toList() : e.value;
      if (items.isEmpty) continue;
      final name = e.value.first.line.section.trim();
      lines.add(() => _SectionHead(name.isEmpty ? 'No section' : name, count: items.length, isNew: fresh.contains(e.key)));
      for (final i in items) {
        lines.add(() => _ItemCard(i, onTap: _busy ? null : () => _edit(i)));
      }
    }
    final sections = groups.keys.where((k) => k.isNotEmpty).length;
    return Column(children: [
      Padding(
        padding: const EdgeInsets.fromLTRB(16, 4, 16, 10),
        child: Glass(
          radius: 18,
          padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 14),
          child: Row(children: [
            _Figure(r.items.length, 'in the file'),
            _Figure(sections, sections == 1 ? 'section' : 'sections'),
            _Figure(r.toAdd, 'to add', color: Tokens.ok),
            _Figure(r.skipped, r.skipped == 1 ? 'problem' : 'problems', color: r.skipped > 0 ? Tokens.bad : null),
          ]),
        ),
      ),
      if (r.skipped > 0)
        Align(
          alignment: AlignmentDirectional.centerStart,
          child: FilterChips(
            options: [('all', 'All', r.items.length), ('problems', 'Problems', r.skipped)],
            selected: _onlyProblems ? 'problems' : 'all',
            onSelected: (code) => setState(() => _onlyProblems = code == 'problems'),
          ),
        ),
      Expanded(
        child: ListView.builder(
          padding: const EdgeInsets.fromLTRB(16, 4, 16, 16),
          itemCount: lines.length + 1,
          itemBuilder: (context, i) => i < lines.length
              ? lines[i]()
              : const Padding(padding: EdgeInsets.only(top: 12), child: MutedText('Tap an item to correct or remove it. What still has a problem is not added.', size: 13)),
        ),
      ),
    ]);
  }

  Widget _doneView(MenuImportResult r) => PageList(bottomPadding: 24, children: [
        SectionCard(title: 'On the menu now', edge: Tokens.ok, children: [
          InfoRow('Added', plural(r.added, 'item')),
          if (r.updated > 0) InfoRow('Updated', plural(r.updated, 'item')),
          if (r.newSections.isNotEmpty) InfoRow('New sections', r.newSections.join(', ')),
          if (r.skipped > 0) InfoRow('Left out', plural(r.skipped, 'item')),
          const SizedBox(height: 8),
          const MutedText('Pictures are added in the menu editor.'),
        ]),
        FilledButton(onPressed: () => Navigator.pop(context), child: const Text('Done')),
        OutlinedButton.icon(onPressed: () => openUrl(context, widget.editorUrl), icon: const Icon(Icons.edit_outlined, size: 18), label: const Text('Open the menu editor')),
      ]);
}

class _Figure extends StatelessWidget {
  const _Figure(this.n, this.label, {this.color});
  final int n;
  final String label;
  final Color? color;

  @override
  Widget build(BuildContext context) => Expanded(
        child: Column(children: [
          Text('$n', style: TextStyle(fontSize: 22, fontWeight: FontWeight.w600, color: color ?? Tokens.hi)),
          Text(label, textAlign: TextAlign.center, style: TextStyle(color: Tokens.muted, fontSize: 12)),
        ]),
      );
}

class _SectionHead extends StatelessWidget {
  const _SectionHead(this.name, {required this.count, required this.isNew});
  final String name;
  final int count;
  final bool isNew;

  @override
  Widget build(BuildContext context) => Padding(
        padding: const EdgeInsets.fromLTRB(4, 14, 4, 8),
        child: Row(children: [
          Flexible(child: PlainText(name, maxLines: 1, style: TextStyle(fontSize: 16, fontWeight: FontWeight.w600, color: Tokens.hi))),
          const SizedBox(width: 8),
          Text('$count', style: TextStyle(color: Tokens.muted)),
          if (isNew) const Padding(padding: EdgeInsetsDirectional.only(start: 8), child: Pill('new section', tone: Tone.info)),
        ]),
      );
}

class _ItemCard extends StatelessWidget {
  const _ItemCard(this.i, {this.onTap});
  final MenuImportItem i;
  final VoidCallback? onTap;

  @override
  Widget build(BuildContext context) {
    final l = i.line;
    final (tone, label) = switch (i.status) {
      'add' => (Tone.ok, 'new'),
      'update' => (Tone.warn, 'update'),
      'same' => (Tone.none, 'no change'),
      _ => (Tone.bad, 'problem'),
    };
    final price = i.priceText ?? (l.price.trim().isEmpty ? 'no price' : l.price);
    final flags = [if (MenuImportRow.yes(l.hidden)) 'hidden', if (MenuImportRow.yes(l.soldOut)) 'sold out', if (i.fromPos) 'from the POS'];
    return Padding(
      padding: const EdgeInsets.only(bottom: 8),
      child: Glass(
        radius: 16,
        edge: i.problem ? Tokens.bad : null,
        padding: const EdgeInsets.fromLTRB(14, 11, 12, 11),
        onTap: onTap,
        child: Row(crossAxisAlignment: CrossAxisAlignment.start, children: [
          Expanded(
            child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
              PlainText(l.name.trim().isEmpty ? '(no name)' : l.name, style: TextStyle(fontWeight: FontWeight.w600, color: Tokens.hi)),
              if (l.description.trim().isNotEmpty) PlainText(l.description, maxLines: 2, style: TextStyle(color: Tokens.muted, fontSize: 13)),
              if (flags.isNotEmpty) Text(flags.join(' · '), style: TextStyle(color: Tokens.muted, fontSize: 13)),
              if (i.message != null)
                Padding(
                  padding: const EdgeInsets.only(top: 3),
                  child: Text(i.message!, style: TextStyle(color: i.problem ? Tokens.bad : Tokens.warn, fontSize: 13, fontWeight: FontWeight.w500)),
                ),
            ]),
          ),
          const SizedBox(width: 10),
          Column(crossAxisAlignment: CrossAxisAlignment.end, children: [
            Text(price, style: TextStyle(fontWeight: FontWeight.w600, color: i.priceText != null ? Tokens.hi : l.price.trim().isEmpty ? Tokens.muted : Tokens.bad)),
            for (final t in i.typePriceTexts) Text(t, style: TextStyle(color: Tokens.muted, fontSize: 12.5)),
            const SizedBox(height: 5),
            Pill(label, tone: tone),
          ]),
        ]),
      ),
    );
  }
}

/// Corrects one item of the file. Gives back the corrected line, or `true` to leave it out.
class _EditItemScreen extends StatefulWidget {
  const _EditItemScreen(this.item, {required this.types, required this.sections});
  final MenuImportItem item;
  final List<(String, String)> types;
  final List<String> sections;

  @override
  State<_EditItemScreen> createState() => _EditItemScreenState();
}

class _EditItemScreenState extends State<_EditItemScreen> {
  late final MenuImportRow _l = widget.item.line;
  late final _name = TextEditingController(text: _l.name);
  late final _section = TextEditingController(text: _l.section);
  late final _description = TextEditingController(text: _l.description);
  late final _price = TextEditingController(text: _l.price);
  late final Map<String, TextEditingController> _typePrices = {for (final (id, _) in widget.types) id: TextEditingController(text: _l.typePrices[id])};
  late bool _hidden = MenuImportRow.yes(_l.hidden);
  late bool _soldOut = MenuImportRow.yes(_l.soldOut);

  @override
  void dispose() {
    for (final c in [_name, _section, _description, _price, ..._typePrices.values]) {
      c.dispose();
    }
    super.dispose();
  }

  /// The file's own word stays when the switch was not touched ("no" is not the same as empty: it shows a hidden item again).
  static String _flag(bool on, String was) => on == MenuImportRow.yes(was) && (on || const {'', 'no'}.contains(was.trim().toLowerCase())) ? was : (on ? 'yes' : 'no');

  void _save() => Navigator.pop<Object>(
        context,
        MenuImportRow(
          row: _l.row,
          section: _section.text.trim(),
          name: _name.text.trim(),
          description: _description.text.trim(),
          price: _price.text.trim(),
          typePrices: {..._l.typePrices, for (final e in _typePrices.entries) e.key: e.value.text.trim()},
          hidden: _flag(_hidden, _l.hidden),
          soldOut: _flag(_soldOut, _l.soldOut),
        ),
      );

  @override
  Widget build(BuildContext context) {
    const gap = SizedBox(height: 12);
    const number = TextInputType.numberWithOptions(decimal: true);
    final typed = _section.text.trim().toLowerCase();
    return Scaffold(
      appBar: AppBar(
        title: PageTitle('Correct the item', 'Row ${_l.row} of the file'),
        actions: [IconButton(tooltip: 'Leave it out', onPressed: () => Navigator.pop<Object>(context, true), icon: Icon(Icons.delete_outline, color: Tokens.bad))],
      ),
      body: ListView(padding: const EdgeInsets.all(16), children: [
        if (widget.item.message != null) ...[
          Text(widget.item.message!, style: TextStyle(color: widget.item.problem ? Tokens.bad : Tokens.warn, fontWeight: FontWeight.w600)),
          gap,
        ],
        TextField(controller: _name, maxLength: 200, textDirection: _dir(_name.text), onChanged: (_) => setState(() {}), decoration: const InputDecoration(labelText: 'Name', counterText: '')),
        gap,
        TextField(controller: _price, keyboardType: number, decoration: const InputDecoration(labelText: 'Price')),
        for (final (id, name) in widget.types) ...[
          gap,
          TextField(controller: _typePrices[id], keyboardType: number, decoration: InputDecoration(labelText: '$name price (optional)', hintText: "By the type's rule")),
        ],
        gap,
        TextField(controller: _section, maxLength: 120, textDirection: _dir(_section.text), onChanged: (_) => setState(() {}), decoration: const InputDecoration(labelText: 'Section (optional)', counterText: '')),
        if (widget.sections.any((s) => s.toLowerCase() != typed)) ...[
          const SizedBox(height: 8),
          Wrap(spacing: 8, runSpacing: 8, children: [
            for (final s in widget.sections)
              ChoiceChip(label: PlainText(s), selected: s.toLowerCase() == typed, onSelected: (_) => setState(() => _section.text = s)),
          ]),
        ],
        gap,
        TextField(
          controller: _description,
          maxLength: 500,
          maxLines: 3,
          minLines: 1,
          textDirection: _dir(_description.text),
          onChanged: (_) => setState(() {}),
          decoration: const InputDecoration(labelText: 'Description (optional)', counterText: ''),
        ),
        const SizedBox(height: 4),
        SwitchListTile(contentPadding: EdgeInsets.zero, title: const Text('Hidden from guests'), value: _hidden, onChanged: (v) => setState(() => _hidden = v)),
        SwitchListTile(contentPadding: EdgeInsets.zero, title: const Text('Sold out'), value: _soldOut, onChanged: (v) => setState(() => _soldOut = v)),
        const SizedBox(height: 16),
        FilledButton(onPressed: _save, child: const Text('Save')),
      ]),
    );
  }

  static TextDirection _dir(String text) => isRtl(text) ? TextDirection.rtl : TextDirection.ltr;
}
