import 'package:flutter/material.dart';
import 'package:intl/intl.dart' show DateFormat;
import 'package:provider/provider.dart';

import '../data/all_branches.dart';
import '../data/shop_data.dart';
import '../l10n.dart';
import '../state/session.dart';
import '../theme.dart';
import '../widgets/common.dart';
import '../widgets/detail.dart';
import '../widgets/motion.dart';
import 'unlock_screen.dart';

/// Every branch side by side, for an admin: what each sold, its stock and prices, and what expires soon, added up on this phone with
/// each branch's own key. The same page as "All branches" on the owner website.
class AllBranchesScreen extends StatelessWidget {
  const AllBranchesScreen({super.key});

  @override
  Widget build(BuildContext context) {
    return ChangeNotifierProvider<AllBranches>(
      create: (ctx) => AllBranches(ctx.read<Session>(), ctx.read<ShopData>())..load(),
      child: DefaultTabController(
        length: 4,
        child: Builder(builder: (context) {
          final all = context.watch<AllBranches>();
          return Scaffold(
            appBar: AppBar(
              title: Text(context.tr('All branches', 'كل الفروع'), style: const TextStyle(fontWeight: FontWeight.w700)),
              actions: [
                IconButton(
                  tooltip: context.tr('Refresh', 'تحديث'),
                  onPressed: all.loading ? null : () => all.load(),
                  icon: const Icon(Icons.refresh),
                ),
              ],
              bottom: PreferredSize(
                preferredSize: const Size.fromHeight(100),
                child: Column(children: [
                  const _PeriodBar(),
                  TabBar(
                    isScrollable: true,
                    tabAlignment: TabAlignment.start,
                    tabs: [
                      Tab(text: context.tr('Overview', 'نظرة عامة')),
                      Tab(text: context.tr('Products sold', 'المنتجات المباعة')),
                      Tab(text: context.tr('Stock and prices', 'المخزون والأسعار')),
                      Tab(text: context.tr('Expiry', 'الصلاحية')),
                    ],
                  ),
                ]),
              ),
            ),
            body: const TabBarView(children: [_Overview(), _Sold(), _Stock(), _Expiry()]),
          );
        }),
      ),
    );
  }
}

class _PeriodBar extends StatelessWidget {
  const _PeriodBar();

  @override
  Widget build(BuildContext context) {
    final all = context.watch<AllBranches>();
    final locale = Localizations.localeOf(context).languageCode;
    String picked() {
      if (all.period != Period.picked || all.pickedFrom == null) return context.tr('Pick dates', 'اختر التواريخ');
      final f = DateFormat('d MMM', locale);
      return '${f.format(all.pickedFrom!)} – ${f.format(all.pickedTo!)}';
    }

    Widget chip(Period p, String label) => Padding(
          padding: const EdgeInsetsDirectional.only(end: 8),
          child: ChoiceChip(
            key: Key('period-${p.name}'),
            label: Text(label),
            selected: all.period == p,
            showCheckmark: false,
            onSelected: (_) async {
              Haptics.tap();
              if (p != Period.picked) {
                all.setPeriod(p);
                return;
              }
              final now = DateTime.now();
              final range = await showDateRangePicker(
                context: context,
                firstDate: DateTime(now.year - 5),
                lastDate: DateTime(now.year, now.month, now.day),
                initialDateRange: all.pickedFrom == null ? null : DateTimeRange(start: all.pickedFrom!, end: all.pickedTo!),
              );
              if (range != null) all.setPeriod(Period.picked, from: range.start, to: range.end);
            },
          ),
        );

    return SizedBox(
      height: 52,
      child: ListView(
        scrollDirection: Axis.horizontal,
        padding: const EdgeInsets.symmetric(horizontal: 16, vertical: 8),
        children: [
          chip(Period.today, context.tr('Today', 'اليوم')),
          chip(Period.yesterday, context.tr('Yesterday', 'أمس')),
          chip(Period.week, context.tr('Last 7 days', 'آخر 7 أيام')),
          chip(Period.month, context.tr('This month', 'هذا الشهر')),
          chip(Period.picked, picked()),
        ],
      ),
    );
  }
}

/// Which branches the totals leave out or may be behind on, said above them.
List<Widget> _notes(BuildContext context, AllBranches all) {
  final out = <Widget>[];
  for (final b in all.branches) {
    final name = b.branch.name;
    final Widget? note = switch (b.state) {
      BranchState.loading => _Note(
          icon: Icons.sync,
          text: context.tr('Reading $name…', 'جارٍ قراءة $name…'),
        ),
      BranchState.locked => _Note(
          icon: Icons.key_outlined,
          bad: true,
          text: context.tr('$name is not counted: it is not open on this phone yet.', '$name غير محسوب: لم يُفتح على هذا الهاتف بعد.'),
          action: context.tr('Open it', 'افتحه'),
          onAction: () => _openBranch(context, b.branch.id, unlock: true),
        ),
      BranchState.failed => _Note(
          icon: Icons.error_outline,
          bad: true,
          text: context.tr('$name is not counted: it could not be read.', '$name غير محسوب: تعذّرت قراءته.'),
          action: context.tr('Try again', 'حاول مجددًا'),
          onAction: () => all.load(),
        ),
      BranchState.ok => _quiet(b)
          ? _Note(
              icon: Icons.schedule,
              text: context.tr('$name may be behind: its shop PC last reached the cloud ${ago(context, b.lastSeen!)}.',
                  'قد يكون $name متأخرًا: آخر اتصال لجهاز المحل ${ago(context, b.lastSeen!)}.'),
            )
          : null,
    };
    if (note != null) out.addAll([note, const SizedBox(height: 8)]);
  }
  return out;
}

bool _quiet(BranchFigures b) => b.lastSeen != null && DateTime.now().difference(b.lastSeen!).inMinutes > 60;

/// Leaves "All branches" for one branch's own screens; [unlock] goes on to its recovery code.
Future<void> _openBranch(BuildContext context, String id, {bool unlock = false}) async {
  final navigator = Navigator.of(context);
  final session = context.read<Session>();
  final changes = context.read<ChangesController>();
  await session.switchBranch(id);
  changes.reset();
  await changes.refresh();
  navigator.pop();
  if (unlock) await navigator.push(MaterialPageRoute<void>(builder: (_) => const UnlockScreen()));
}

class _Note extends StatelessWidget {
  const _Note({required this.icon, required this.text, this.bad = false, this.action, this.onAction});
  final IconData icon;
  final String text;
  final bool bad;
  final String? action;
  final VoidCallback? onAction;

  @override
  Widget build(BuildContext context) {
    final fg = bad ? Tokens.danger : Tokens.muted;
    return Container(
      padding: const EdgeInsets.fromLTRB(12, 8, 8, 8),
      decoration: BoxDecoration(color: bad ? Tokens.dangerBg : Colors.white, borderRadius: BorderRadius.circular(10), border: bad ? null : Border.all(color: Tokens.border)),
      child: Row(children: [
        Icon(icon, size: 18, color: fg),
        const SizedBox(width: 10),
        Expanded(child: Text(text, style: TextStyle(fontSize: 13, color: bad ? Tokens.danger : Tokens.ink, height: 1.35))),
        if (action != null) TextButton(onPressed: onAction, child: Text(action!)),
      ]),
    );
  }
}

String _sumText(List<MoneySum> parts) => parts.isEmpty ? '-' : parts.map((p) => money(p.amount, p.currency.notation)).join(' + ');

/// The tab's list, with the notes on top and pull-to-refresh.
class _TabList extends StatelessWidget {
  const _TabList({required this.children});
  final List<Widget> children;

  @override
  Widget build(BuildContext context) {
    final all = context.watch<AllBranches>();
    return RefreshIndicator(
      onRefresh: all.load,
      child: ListView(
        physics: const AlwaysScrollableScrollPhysics(),
        padding: const EdgeInsets.fromLTRB(16, 16, 16, 32),
        children: [..._notes(context, all), ...children],
      ),
    );
  }
}

class _Overview extends StatelessWidget {
  const _Overview();

  @override
  Widget build(BuildContext context) {
    final all = context.watch<AllBranches>();
    final sums = [for (final b in all.ready) all.sumsOf(b)];
    final byId = {for (final s in sums) s.figures.branch.id: s};
    final sales = AllBranches.addUp(sums, (s) => s.sales);
    final receipts = sums.fold<int>(0, (a, s) => a + s.receipts);
    final average = [for (final p in sales) MoneySum(p.currency)..amount = receipts == 0 ? 0 : p.amount / receipts];
    final counted = sums.length;
    // Until every branch has answered, a total would be a partial one: none is shown.
    final reading = all.loading;
    String shown(List<MoneySum> parts) => reading ? '…' : _sumText(parts);

    return _TabList(children: [
      StatCard(
        dark: true,
        label: reading || counted == all.branches.length
            ? context.tr('Sales, all branches', 'المبيعات، كل الفروع')
            : context.tr('Sales, $counted of ${all.branches.length} branches', 'المبيعات، $counted من ${all.branches.length} فروع'),
        value: shown(sales),
        sub: reading ? context.tr('Reading the branches…', 'جارٍ قراءة الفروع…') : context.tr('$receipts receipts', '$receipts إيصال'),
      ),
      const SizedBox(height: 10),
      RowGroup(children: [
        Fact(context.tr('Average basket', 'متوسط السلة'), shown(average)),
        Fact(context.tr('Expenses', 'المصاريف'), shown(AllBranches.addUp(sums, (s) => s.expenses))),
        Fact(context.tr('Customers owe', 'ديون الزبائن'), shown(AllBranches.addUp(sums, (s) => s.owed))),
      ]),
      SectionTitle(context.tr('By branch', 'حسب الفرع')),
      RowGroup(children: [
        for (final b in all.branches)
          TapRow(
            onTap: () => _openBranch(context, b.branch.id, unlock: b.state == BranchState.locked),
            child: _BranchRow(figures: b, sums: byId[b.branch.id]),
          ),
      ]),
      const SizedBox(height: 12),
      Text(
        context.tr(
          'Each branch\'s money is added up in its main currency at its own exchange rates. Products are matched on their barcode only.',
          'تُجمع أموال كل فرع بعملته الرئيسية وبأسعار صرفه. تُطابق المنتجات بالباركود فقط.',
        ),
        style: const TextStyle(fontSize: 12, color: Tokens.muted, height: 1.5),
      ),
    ]);
  }
}

class _BranchRow extends StatelessWidget {
  const _BranchRow({required this.figures, required this.sums});
  final BranchFigures figures;
  final BranchSums? sums;

  @override
  Widget build(BuildContext context) {
    final s = sums;
    final seen = figures.lastSeen;
    final minutes = seen == null ? null : DateTime.now().difference(seen).inMinutes;
    final contact = seen == null
        ? Chip2(context.tr('Not connected', 'غير متصل'), bg: Tokens.dangerBg, fg: Tokens.danger)
        : Chip2(ago(context, seen),
            bg: minutes! <= 10 ? Tokens.successBg : (minutes <= 60 ? Tokens.warningBg : Tokens.dangerBg),
            fg: minutes <= 10 ? Tokens.success : (minutes <= 60 ? Tokens.warning : Tokens.danger));
    final muted = const TextStyle(fontSize: 13, color: Tokens.muted);
    return Padding(
      padding: const EdgeInsets.symmetric(horizontal: 14, vertical: 12),
      child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
        Row(children: [
          Expanded(child: Text(figures.branch.name, style: const TextStyle(fontSize: 15, fontWeight: FontWeight.w700))),
          contact,
        ]),
        const SizedBox(height: 6),
        if (s != null) ...[
          Row(children: [
            Expanded(child: Text(context.tr('${s.receipts} receipts', '${s.receipts} إيصال'), style: muted)),
            Text(money(s.sales, s.main.notation), style: const TextStyle(fontSize: 16, fontWeight: FontWeight.w700)),
          ]),
          if (s.other.isNotEmpty)
            Text(
              context.tr('Taken as ', 'مقبوض كـ ') + s.other.entries.map((e) => money(e.value, e.key)).join(' + '),
              style: muted,
            ),
          const SizedBox(height: 2),
          Text(
            '${context.tr('Expenses', 'المصاريف')} ${money(s.expenses, s.main.notation)} · ${context.tr('Owed', 'ديون')} ${money(s.owed, s.main.notation)}',
            style: muted,
          ),
        ] else
          Text(
            switch (figures.state) {
              BranchState.loading => context.tr('Reading…', 'جارٍ القراءة…'),
              BranchState.locked => context.tr('Recovery code needed', 'يلزم رمز الاسترداد'),
              _ => context.tr('Could not be read', 'تعذّرت القراءة'),
            },
            style: TextStyle(fontSize: 13, color: figures.state == BranchState.loading ? Tokens.muted : Tokens.danger),
          ),
      ]),
    );
  }
}

/// A search box shared by the product tabs.
class _Search extends StatelessWidget {
  const _Search({required this.onChanged});
  final ValueChanged<String> onChanged;

  @override
  Widget build(BuildContext context) => Padding(
        padding: const EdgeInsets.only(bottom: 10),
        child: TextField(
          onChanged: onChanged,
          decoration: InputDecoration(
            prefixIcon: const Icon(Icons.search),
            hintText: context.tr('Search by name or barcode', 'ابحث بالاسم أو الباركود'),
            isDense: true,
          ),
        ),
      );
}

bool _matches(String q, String name, String barcode) {
  final query = q.trim().toLowerCase();
  return query.isEmpty || name.toLowerCase().contains(query) || barcode.contains(query);
}

const _pageSize = 100;

class _Sold extends StatefulWidget {
  const _Sold();
  @override
  State<_Sold> createState() => _SoldState();
}

class _SoldState extends State<_Sold> {
  String _q = '';
  int _show = _pageSize;

  @override
  Widget build(BuildContext context) {
    final all = context.watch<AllBranches>();
    final sums = [for (final b in all.ready) all.sumsOf(b)];
    final sold = all.sold(sums);
    final rows = [for (final r in sold.rows) if (_matches(_q, r.name, r.barcode)) r];
    final loose = [for (final r in sold.loose) if (_matches(_q, r.name, '')) r];
    final names = {for (final b in all.ready) b.branch.id: b.branch.name};

    return _TabList(children: [
      _Search(onChanged: (v) => setState(() {
            _q = v;
            _show = _pageSize;
          })),
      RowGroup(
        emptyText: context.tr('Nothing sold in this period.', 'لم يُبع شيء في هذه الفترة.'),
        children: [
          for (final r in rows.take(_show))
            Padding(
              padding: const EdgeInsets.symmetric(horizontal: 14, vertical: 12),
              child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
                Row(crossAxisAlignment: CrossAxisAlignment.start, children: [
                  Expanded(
                    child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
                      Text(r.name, style: const TextStyle(fontWeight: FontWeight.w700)),
                      Text(r.barcode, textDirection: TextDirection.ltr, style: const TextStyle(fontSize: 12, color: Tokens.muted, fontFamily: 'monospace')),
                    ]),
                  ),
                  const SizedBox(width: 8),
                  Column(crossAxisAlignment: CrossAxisAlignment.end, children: [
                    Text(_sumText(r.amounts.values.toList()), style: const TextStyle(fontWeight: FontWeight.w700)),
                    Text(context.tr('${qty(r.quantity)} sold', 'بيع ${qty(r.quantity)}'), style: const TextStyle(fontSize: 12, color: Tokens.muted)),
                  ]),
                ]),
                const SizedBox(height: 4),
                Text(
                  [for (final e in names.entries) '${e.value} ${r.at.containsKey(e.key) ? qty(r.at[e.key]!) : '-'}'].join(' · '),
                  style: const TextStyle(fontSize: 13, color: Tokens.ink),
                ),
              ]),
            ),
        ],
      ),
      if (rows.length > _show)
        TextButton(onPressed: () => setState(() => _show += _pageSize), child: Text(context.tr('Show more', 'عرض المزيد'))),
      if (loose.isNotEmpty) ...[
        SectionTitle(context.tr('Not matched: no barcode', 'غير مطابق: بلا باركود')),
        RowGroup(children: [
          for (final r in loose)
            Fact('${r.name} · ${r.branch}', '${qty(r.quantity)} · ${money(r.amount, r.currency.notation)}'),
        ]),
      ],
    ]);
  }
}

enum _StockFilter { all, low, prices }

class _Stock extends StatefulWidget {
  const _Stock();
  @override
  State<_Stock> createState() => _StockState();
}

class _StockState extends State<_Stock> {
  String _q = '';
  _StockFilter _filter = _StockFilter.all;
  int _show = _pageSize;

  @override
  Widget build(BuildContext context) {
    final all = context.watch<AllBranches>();
    final stock = all.stock();
    final names = {for (final b in all.ready) b.branch.id: b.branch.name};
    final lowCount = stock.rows.where((r) => r.low).length;
    final diffCount = stock.rows.where((r) => r.pricesDiffer).length;
    final rows = [
      for (final r in stock.rows)
        if (_matches(_q, r.name, r.barcode) &&
            (_filter == _StockFilter.all || (_filter == _StockFilter.low && r.low) || (_filter == _StockFilter.prices && r.pricesDiffer)))
          r,
    ];
    final loose = [for (final r in stock.loose) if (_filter == _StockFilter.all && _matches(_q, r.name, '')) r];

    Widget filter(_StockFilter f, String label, int n) => Padding(
          padding: const EdgeInsetsDirectional.only(end: 8),
          child: ChoiceChip(
            label: Text('$label  $n'),
            selected: _filter == f,
            showCheckmark: false,
            onSelected: (_) => setState(() {
              _filter = f;
              _show = _pageSize;
            }),
          ),
        );

    return _TabList(children: [
      _Search(onChanged: (v) => setState(() {
            _q = v;
            _show = _pageSize;
          })),
      SingleChildScrollView(
        scrollDirection: Axis.horizontal,
        child: Row(children: [
          filter(_StockFilter.all, context.tr('All', 'الكل'), stock.rows.length),
          filter(_StockFilter.low, context.tr('Low or out', 'منخفض أو نافد'), lowCount),
          filter(_StockFilter.prices, context.tr('Prices differ', 'الأسعار مختلفة'), diffCount),
        ]),
      ),
      const SizedBox(height: 10),
      RowGroup(
        emptyText: context.tr('No products here.', 'لا منتجات هنا.'),
        children: [
          for (final r in rows.take(_show))
            Padding(
              padding: const EdgeInsets.symmetric(horizontal: 14, vertical: 12),
              child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
                Row(crossAxisAlignment: CrossAxisAlignment.start, children: [
                  Expanded(
                    child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
                      Text(r.name, style: const TextStyle(fontWeight: FontWeight.w700)),
                      Text(r.barcode, textDirection: TextDirection.ltr, style: const TextStyle(fontSize: 12, color: Tokens.muted, fontFamily: 'monospace')),
                    ]),
                  ),
                  const SizedBox(width: 8),
                  Column(crossAxisAlignment: CrossAxisAlignment.end, children: [
                    Text('${qty(r.quantity)} ${r.unit}'.trim(), style: const TextStyle(fontWeight: FontWeight.w700)),
                    Text(context.tr('in stock', 'في المخزون'), style: const TextStyle(fontSize: 12, color: Tokens.muted)),
                  ]),
                ]),
                if (r.pricesDiffer || r.low)
                  Padding(
                    padding: const EdgeInsets.only(top: 6),
                    child: Wrap(spacing: 6, children: [
                      if (r.pricesDiffer) Chip2(context.tr('Prices differ', 'الأسعار مختلفة'), bg: Tokens.warningBg, fg: Tokens.warning),
                      if (r.low) Chip2(context.tr('Low or out somewhere', 'منخفض أو نافد في فرع'), bg: Tokens.dangerBg, fg: Tokens.danger),
                    ]),
                  ),
                const SizedBox(height: 6),
                for (final e in names.entries) _BranchStockLine(name: e.value, at: r.at[e.key]),
              ]),
            ),
        ],
      ),
      if (rows.length > _show)
        TextButton(onPressed: () => setState(() => _show += _pageSize), child: Text(context.tr('Show more', 'عرض المزيد'))),
      if (loose.isNotEmpty) ...[
        SectionTitle(context.tr('Not matched: no barcode', 'غير مطابق: بلا باركود')),
        RowGroup(children: [
          for (final r in loose)
            Fact('${r.name} · ${r.branch}', '${qty(r.at.quantity)} ${r.at.unit} · ${money(r.at.price, r.at.currency.notation)}'.replaceAll('  ', ' ')),
        ]),
      ],
    ]);
  }
}

class _BranchStockLine extends StatelessWidget {
  const _BranchStockLine({required this.name, required this.at});
  final String name;
  final BranchStock? at;

  @override
  Widget build(BuildContext context) {
    final s = at;
    final color = s == null ? Tokens.muted : (s.level == 0 ? Tokens.danger : (s.level == 1 ? Tokens.warning : Tokens.ink));
    return Padding(
      padding: const EdgeInsets.only(top: 2),
      child: Row(children: [
        Expanded(child: Text(name, style: const TextStyle(fontSize: 13, color: Tokens.muted))),
        if (s == null)
          Text(context.tr('Not there', 'غير موجود'), style: const TextStyle(fontSize: 13, color: Tokens.muted))
        else ...[
          Text('${qty(s.quantity)} ${s.unit}'.trim(), style: TextStyle(fontSize: 13, fontWeight: FontWeight.w700, color: color)),
          const SizedBox(width: 10),
          SizedBox(
            width: 76,
            child: Text(money(s.price, s.currency.notation), textAlign: TextAlign.end, style: const TextStyle(fontSize: 13, color: Tokens.muted)),
          ),
        ],
      ]),
    );
  }
}

class _Expiry extends StatelessWidget {
  const _Expiry();

  @override
  Widget build(BuildContext context) {
    final all = context.watch<AllBranches>();
    final list = all.expiry();
    final locale = Localizations.localeOf(context).languageCode;
    return _TabList(children: [
      RowGroup(
        emptyText: context.tr('Nothing expires in the next 30 days.', 'لا شيء تنتهي صلاحيته خلال 30 يومًا.'),
        children: [
          for (final x in list)
            Padding(
              padding: const EdgeInsets.symmetric(horizontal: 14, vertical: 12),
              child: Row(children: [
                Expanded(
                  child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
                    Text(x.name, style: const TextStyle(fontWeight: FontWeight.w700)),
                    Text('${x.branch} · ${qty(x.quantity)} ${x.unit}'.trim(), style: const TextStyle(fontSize: 13, color: Tokens.muted)),
                  ]),
                ),
                const SizedBox(width: 8),
                Column(crossAxisAlignment: CrossAxisAlignment.end, children: [
                  x.days < 0
                      ? Chip2(context.tr('Expired', 'منتهي'), bg: Tokens.dangerBg, fg: Tokens.danger)
                      : x.days == 0
                          ? Chip2(context.tr('Today', 'اليوم'), bg: Tokens.dangerBg, fg: Tokens.danger)
                          : Chip2(context.tr('In ${x.days} days', 'بعد ${x.days} يوم'),
                              bg: x.days <= 7 ? Tokens.warningBg : const Color(0xFFE1F0F1), fg: x.days <= 7 ? Tokens.warning : Tokens.primary),
                  const SizedBox(height: 4),
                  Text(DateFormat('d MMM yyyy', locale).format(x.when), style: const TextStyle(fontSize: 12, color: Tokens.muted)),
                ]),
              ]),
            ),
        ],
      ),
      const SizedBox(height: 12),
      Text(
        context.tr('Batches still in stock that have expired or expire within 30 days, at every branch.',
            'الدفعات الموجودة في المخزون المنتهية أو التي تنتهي خلال 30 يومًا في كل الفروع.'),
        style: const TextStyle(fontSize: 12, color: Tokens.muted, height: 1.5),
      ),
    ]);
  }
}
