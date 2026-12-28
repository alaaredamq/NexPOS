import 'dart:async';

import 'package:flutter/material.dart';
import 'package:provider/provider.dart';

import '../api/models.dart';
import '../state/session.dart';
import '../util/files.dart';
import '../util/format.dart';
import '../widgets/common.dart';
import '../widgets/console.dart';
import '../widgets/fx.dart';
import 'licence_screens.dart';

/// Every POS licence key the cloud knows about, of every client.
class LicencesScreen extends StatefulWidget {
  const LicencesScreen({super.key, this.show = 'current'});

  /// Which ones to start with: `current`, `attention`, `unassigned` or `all`.
  final String show;

  @override
  State<LicencesScreen> createState() => _LicencesScreenState();
}

class _LicencesScreenState extends State<LicencesScreen> {
  static const _shows = [('current', 'In force', null), ('attention', 'Needs you', null), ('unassigned', 'Not linked', null), ('all', 'All', null)];

  final _list = GlobalKey<LoaderState<List<Licence>>>();
  late String _show = widget.show;
  String _search = '';
  Timer? _debounce;

  @override
  void dispose() {
    _debounce?.cancel();
    super.dispose();
  }

  /// The issued.csv next to the private key: every key issued on the PC, with its details but not the key text.
  Future<void> _importCsv() async {
    if (!await confirm(context,
        title: 'Import issued.csv?',
        message: 'Choose the issued.csv kept next to your signing key on your PC. Each key in it is recorded and linked to the client with that Machine ID or exact name; the rest wait under "Not linked". Importing again skips what is already here.',
        yes: 'Choose the file')) {
      return;
    }
    if (!mounted) return;
    final api = context.read<Session>().api;
    LicenceImport? r;
    await act(context, () async {
      final file = await Files.pick(const ['csv']);
      if (file != null) r = await api.importLicences(file.bytes);
    });
    if (r == null || !mounted) return;
    await showGlassDialog<void>(
      context,
      (context) => AlertDialog(
        scrollable: true,
        title: const Text('issued.csv imported'),
        content: Text([
          '${plural(r!.added, 'key')} added, ${r!.linked} linked to a client, ${r!.alreadyKnown} already here.',
          if (r!.problems.isNotEmpty) '\nNot read:\n${r!.problems.join('\n')}',
        ].join('\n')),
        actions: [FilledButton(onPressed: () => Navigator.pop(context), child: const Text('OK'))],
      ),
    );
  }

  @override
  Widget build(BuildContext context) {
    return Scaffold(
      appBar: AppBar(
        title: const Text('Licences'),
        actions: [
          PopupMenuButton<String>(
            tooltip: 'More',
            onSelected: (a) => a == 'csv' ? _importCsv() : openPage<bool>(context, const RecordLicenceScreen()),
            itemBuilder: (_) => const [
              PopupMenuItem(value: 'record', child: Text('Record a key issued elsewhere')),
              PopupMenuItem(value: 'csv', child: Text('Import issued.csv')),
            ],
          ),
        ],
      ),
      floatingActionButton: GlowFab(onPressed: () => openPage<bool>(context, const IssueLicenceScreen()), icon: Icons.key, label: 'Issue a key'),
      body: Column(children: [
        Padding(
          padding: const EdgeInsets.fromLTRB(16, 4, 16, 8),
          child: SearchBox(
            hint: 'Search Machine ID, serial or name',
            onChanged: (v) {
              _search = v;
              _debounce?.cancel();
              _debounce = Timer(const Duration(milliseconds: 350), () => _list.currentState?.reload());
            },
          ),
        ),
        Align(
          alignment: AlignmentDirectional.centerStart,
          child: FilterChips(
            options: _shows,
            selected: _show,
            onSelected: (code) {
              setState(() => _show = code);
              _list.currentState?.reload();
            },
          ),
        ),
        Expanded(
          child: Loader<List<Licence>>(
            key: _list,
            load: (api) => api.licences(show: _show, search: _search.trim()),
            builder: (context, list, reload) => list.isEmpty
                ? ListView(children: const [EmptyState(icon: Icons.key_off_outlined, title: 'No licence here', message: 'Issue a key, or record one issued before.')])
                : ListView.separated(
                    physics: const AlwaysScrollableScrollPhysics(),
                    padding: const EdgeInsets.fromLTRB(16, 8, 16, 96),
                    itemCount: list.length,
                    separatorBuilder: (_, _) => const SizedBox(height: 8),
                    itemBuilder: (context, i) => Rise(
                      key: ValueKey(list[i].id),
                      index: i,
                      sideways: true,
                      child: Glass(
                        radius: 18,
                        padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 2),
                        child: LicenceTile(list[i], showClient: true, onTap: () => openPage<void>(context, LicenceScreen(licenceId: list[i].id))),
                      ),
                    ),
                  ),
          ),
        ),
      ]),
    );
  }
}
