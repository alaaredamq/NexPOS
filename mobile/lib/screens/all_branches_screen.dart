import 'dart:math' as math;

import 'package:flutter/material.dart';
import 'package:intl/intl.dart' show DateFormat, NumberFormat;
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

/// Every branch side by side, for an admin: what each sold, its stock and prices, what expires soon, its cash and its VAT, added up on this phone with
/// each branch's own key. The same page as "All branches" on the owner website.
class AllBranchesScreen extends StatelessWidget {
  const AllBranchesScreen({super.key});

  @override
  Widget build(BuildContext context) {
    return ChangeNotifierProvider<AllBranches>(
      create: (ctx) => AllBranches(ctx.read<Session>(), ctx.read<ShopData>())..load(),
      child: DefaultTabController(
        length: 6,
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
                      Tab(text: context.tr('Cash', 'النقد')),
                      Tab(text: context.tr('VAT', 'الضريبة')),
                    ],
                  ),
                ]),
              ),
            ),
            body: const TabBarView(children: [_Overview(), _Sold(), _Stock(), _Expiry(), _Cash(), _Vat()]),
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
          chip(Period.quarter, context.tr('This quarter', 'هذا الربع')),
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
    final chart = reading || sums.isEmpty ? null : all.salesChart();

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
      if (chart != null)
        for (final (i, g) in chart.groups.indexed) ...[
          SectionTitle(chart.groups.length > 1 ? '${_chartTitle(context, chart.step)} (${g.currency.notation})' : _chartTitle(context, chart.step)),
          SalesChartCard(key: ValueKey('${all.from}|${all.end}|$i'), chart: chart, group: g),
        ],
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

/// Lines of amounts, one currency under the other when there are several.
String _lines(List<MoneySum> parts, {bool signed = false}) => parts.isEmpty
    ? '-'
    : parts.map((p) => '${signed && p.amount > 0.0049 ? '+' : ''}${money(p.amount.abs() < 0.005 ? 0 : p.amount, p.currency.notation)}').join('\n');

String _since(BuildContext context, DateTime d) {
  final now = DateTime.now();
  final locale = Localizations.localeOf(context).languageCode;
  final sameDay = d.year == now.year && d.month == now.month && d.day == now.day;
  return DateFormat(sameDay ? 'HH:mm' : 'd MMM, HH:mm', locale).format(d);
}

class _Cash extends StatelessWidget {
  const _Cash();

  @override
  Widget build(BuildContext context) {
    final all = context.watch<AllBranches>();
    final list = [for (final b in all.ready) all.cashOf(b)];
    final byId = {for (final c in list) c.figures.branch.id: c};
    final reading = all.loading;
    final now = AllBranches.nonZero(AllBranches.sumParts(list.map((c) => c.now)));
    final open = list.fold<int>(0, (a, c) => a + c.openCount);
    final shifts = list.fold<int>(0, (a, c) => a + c.shifts);
    final off = list.fold<int>(0, (a, c) => a + c.off);
    final diff = AllBranches.nonZero(AllBranches.sumParts(list.map((c) => c.difference)));
    const muted = TextStyle(fontSize: 13, color: Tokens.muted);
    final short = diff.any((p) => p.amount < -0.009);

    return _TabList(children: [
      StatCard(
        dark: true,
        label: context.tr('In the drawers now', 'في الأدراج الآن'),
        value: reading ? '…' : (open == 0 ? '-' : _lines(now)),
        sub: reading ? context.tr('Reading the branches…', 'جارٍ قراءة الفروع…') : context.tr('$open drawers open', '$open أدراج مفتوحة'),
      ),
      SectionTitle(context.tr('Open drawers', 'الأدراج المفتوحة')),
      RowGroup(children: [
        for (final b in all.branches)
          Padding(
            key: Key('cash-${b.branch.id}'),
            padding: const EdgeInsets.symmetric(horizontal: 14, vertical: 12),
            child: Row(crossAxisAlignment: CrossAxisAlignment.start, children: [
              Expanded(
                child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
                  Text(b.branch.name, style: const TextStyle(fontSize: 15, fontWeight: FontWeight.w700)),
                  if (byId[b.branch.id] case final c?) ...[
                    if (c.open.isEmpty) Text(context.tr('Closed', 'مغلق'), style: muted),
                    for (final o in c.open)
                      Text(
                        o.tooOld
                            ? context.tr('${o.cashier}, open since ${_since(context, o.since)}: too long ago to work out here',
                                '${o.cashier}، مفتوح منذ ${_since(context, o.since)}: قديم جدًا لحسابه هنا')
                            : context.tr('${o.cashier}, since ${_since(context, o.since)}', '${o.cashier}، منذ ${_since(context, o.since)}'),
                        style: muted,
                      ),
                  ] else
                    Text(_stateText(context, b), style: muted),
                ]),
              ),
              const SizedBox(width: 8),
              Text(
                (byId[b.branch.id]?.openCount ?? 0) > 0 ? _lines(AllBranches.nonZero(byId[b.branch.id]!.now)) : '-',
                textAlign: TextAlign.end,
                style: const TextStyle(fontSize: 15, fontWeight: FontWeight.w700),
              ),
            ]),
          ),
      ]),
      SectionTitle(context.tr('Closed shifts in this period', 'الورديات المغلقة في هذه الفترة')),
      RowGroup(children: [
        for (final b in all.branches)
          Padding(
            padding: const EdgeInsets.symmetric(horizontal: 14, vertical: 12),
            child: Row(crossAxisAlignment: CrossAxisAlignment.start, children: [
              Expanded(
                child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
                  Text(b.branch.name, style: const TextStyle(fontSize: 15, fontWeight: FontWeight.w700)),
                  if (byId[b.branch.id] case final c?)
                    Text(
                      c.shifts == 0
                          ? context.tr('No shift closed', 'لم تُغلق أي وردية')
                          : context.tr(
                              '${c.shifts == 1 ? '1 shift' : '${c.shifts} shifts'} · expected ${_sumText(AllBranches.nonZero(c.expected))} · counted ${_sumText(AllBranches.nonZero(c.counted))}',
                              '${c.shifts} ورديات · المتوقع ${_sumText(AllBranches.nonZero(c.expected))} · المعدود ${_sumText(AllBranches.nonZero(c.counted))}'),
                      style: muted,
                    )
                  else
                    Text(_stateText(context, b), style: muted),
                ]),
              ),
              const SizedBox(width: 8),
              if (byId[b.branch.id] case final c? when c.shifts > 0)
                Text(
                  _lines(AllBranches.nonZero(c.difference), signed: true),
                  textAlign: TextAlign.end,
                  style: TextStyle(fontSize: 15, fontWeight: FontWeight.w700, color: c.difference.any((p) => p.amount < -0.009) ? Tokens.danger : Tokens.ink),
                ),
            ]),
          ),
      ]),
      const SizedBox(height: 10),
      RowGroup(children: [
        Fact(context.tr('Shifts closed', 'الورديات المغلقة'), reading ? '…' : '$shifts'),
        Fact(context.tr('With a difference', 'فيها فرق'), reading ? '…' : '$off'),
        Fact(context.tr('Short or over, all branches', 'نقص أو زيادة، كل الفروع'), reading || shifts == 0 ? '-' : _lines(diff, signed: true),
            color: short ? Tokens.danger : null),
      ]),
      const SizedBox(height: 12),
      Text(
        context.tr(
          'Expected cash is worked out the way each branch\'s POS does it: opening cash, plus cash sales, less cash taken out. Each currency is counted on its own.',
          'يُحسب النقد المتوقع كما يحسبه نظام نقاط البيع في كل فرع: نقد الافتتاح، زائد المبيعات النقدية، ناقص النقد المسحوب. تُعد كل عملة وحدها.',
        ),
        style: const TextStyle(fontSize: 12, color: Tokens.muted, height: 1.5),
      ),
    ]);
  }
}

String _stateText(BuildContext context, BranchFigures b) => switch (b.state) {
      BranchState.loading => context.tr('Reading…', 'جارٍ القراءة…'),
      BranchState.locked => context.tr('Recovery code needed', 'يلزم رمز الاسترداد'),
      _ => context.tr('Could not be read', 'تعذّرت القراءة'),
    };

class _Vat extends StatelessWidget {
  const _Vat();

  @override
  Widget build(BuildContext context) {
    final all = context.watch<AllBranches>();
    final list = [for (final b in all.ready) all.vatOf(b)];
    final byId = {for (final v in list) v.figures.branch.id: v};
    final reading = all.loading;
    final locale = Localizations.localeOf(context).languageCode;
    // The pounds as the shops write them (their LBP currency's sign), as on the cash tab.
    final lbp = [
      for (final b in all.ready)
        for (final e in b.live('Currencies'))
          if (text(e.value['Code']) == 'LBP') text(e.value['Notation']),
    ].firstWhere((n) => n.isNotEmpty, orElse: () => context.tr('LBP', 'ل.ل'));
    String l(double n) => money(n.roundToDouble(), lbp);
    double sum(double Function(BranchVat v) pick) => list.fold(0, (a, v) => a + pick(v));
    final net = sum((v) => v.net);
    const muted = TextStyle(fontSize: 13, color: Tokens.muted);

    return _TabList(children: [
      StatCard(
        dark: true,
        label: net >= 0 ? context.tr('VAT to pay, all branches', 'الضريبة المستحقة، كل الفروع') : context.tr('VAT credit, all branches', 'رصيد الضريبة، كل الفروع'),
        value: reading ? '…' : l(net.abs()),
        sub: reading ? context.tr('Reading the branches…', 'جارٍ قراءة الفروع…') : context.tr('Before the credit carried from the last return', 'قبل الرصيد المدوّر من التصريح السابق'),
      ),
      const SizedBox(height: 10),
      RowGroup(children: [
        Fact(context.tr('VAT on sales (100)', 'الضريبة على المبيعات (100)'), reading ? '…' : l(sum((v) => v.output))),
        Fact(context.tr('VAT on purchases (200)', 'الضريبة على المشتريات (200)'), reading ? '…' : l(sum((v) => v.purchases))),
        Fact(context.tr('VAT on expenses (210)', 'الضريبة على المصاريف (210)'), reading ? '…' : l(sum((v) => v.expenses))),
      ]),
      SectionTitle(context.tr('Amounts before VAT', 'المبالغ قبل الضريبة')),
      RowGroup(children: [
        Fact(context.tr('Taxable sales (100)', 'المبيعات الخاضعة (100)'), reading ? '…' : l(sum((v) => v.box100))),
        Fact(context.tr('Zero-rated sales (130)', 'المعفاة مع حق الحسم (130)'), reading ? '…' : l(sum((v) => v.box130))),
        Fact(context.tr('Exempt sales (140)', 'المعفاة دون حق الحسم (140)'), reading ? '…' : l(sum((v) => v.box140))),
        Fact(context.tr('Purchases (200)', 'المشتريات (200)'), reading ? '…' : l(sum((v) => v.box200))),
        Fact(context.tr('Expenses (210)', 'المصاريف (210)'), reading ? '…' : l(sum((v) => v.box210))),
      ]),
      SectionTitle(context.tr('By branch', 'حسب الفرع')),
      RowGroup(children: [
        for (final b in all.branches)
          Padding(
            key: Key('vat-${b.branch.id}'),
            padding: const EdgeInsets.symmetric(horizontal: 14, vertical: 12),
            child: switch (byId[b.branch.id]) {
              null => Row(children: [
                  Expanded(child: Text(b.branch.name, style: const TextStyle(fontSize: 15, fontWeight: FontWeight.w700))),
                  Text(_stateText(context, b), style: muted),
                ]),
              final v => Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
                  Row(crossAxisAlignment: CrossAxisAlignment.start, children: [
                    Expanded(child: Text(b.branch.name, style: const TextStyle(fontSize: 15, fontWeight: FontWeight.w700))),
                    Column(crossAxisAlignment: CrossAxisAlignment.end, children: [
                      Text(l(v.net.abs()), style: const TextStyle(fontSize: 15, fontWeight: FontWeight.w700)),
                      Text(v.net >= 0 ? context.tr('to pay', 'للدفع') : context.tr('credit', 'رصيد'), style: muted),
                    ]),
                  ]),
                  Text(
                    context.tr('On sales ${l(v.output)}\nOn purchases ${l(v.purchases)}\nOn expenses ${l(v.expenses)}',
                        'على المبيعات ${l(v.output)}\nعلى المشتريات ${l(v.purchases)}\nعلى المصاريف ${l(v.expenses)}'),
                    style: muted,
                  ),
                  const SizedBox(height: 4),
                  Text(
                    [
                      context.tr('Before VAT: taxable sales ${l(v.box100)}', 'قبل الضريبة: المبيعات الخاضعة ${l(v.box100)}'),
                      if (v.box130 != 0) context.tr('Zero-rated sales ${l(v.box130)}', 'المعفاة مع حق الحسم ${l(v.box130)}'),
                      if (v.box140 != 0) context.tr('Exempt sales ${l(v.box140)}', 'المعفاة دون حق الحسم ${l(v.box140)}'),
                      context.tr('Purchases ${l(v.box200)}', 'المشتريات ${l(v.box200)}'),
                      context.tr('Expenses ${l(v.box210)}', 'المصاريف ${l(v.box210)}'),
                    ].join('\n'),
                    style: muted,
                  ),
                  Text(
                    v.filedTo == null
                        ? context.tr('Not filed yet', 'لم يُقدَّم بعد')
                        : context.tr('Filed up to ${DateFormat('d MMM yyyy', locale).format(v.filedTo!)}',
                            'مقدَّم حتى ${DateFormat('d MMM yyyy', locale).format(v.filedTo!)}'),
                    style: muted,
                  ),
                  if (v.registered == false) Text(context.tr('Not registered for VAT', 'غير مسجل في الضريبة'), style: muted),
                  if (v.missing > 0)
                    Text(context.tr('${v.missing} with VAT but no pounds figure, left out', '${v.missing} عليها ضريبة بلا مبلغ بالليرة، غير محسوبة'),
                        style: const TextStyle(fontSize: 13, color: Tokens.warning)),
                  if (v.atTodaysRate > 0)
                    Text(context.tr('${v.atTodaysRate} saved no rate of their day: today\'s rate used', '${v.atTodaysRate} بلا سعر يومها: حُسبت بسعر اليوم'),
                        style: const TextStyle(fontSize: 13, color: Tokens.warning)),
                  if (v.withoutLbp > 0)
                    Text(context.tr('${v.withoutLbp} left out: the branch has no LBP currency', '${v.withoutLbp} غير محسوبة: لا عملة ليرة في الفرع'),
                        style: const TextStyle(fontSize: 13, color: Tokens.warning)),
                ]),
            },
          ),
      ]),
      const SizedBox(height: 12),
      Text(
        context.tr(
          'In Lebanese pounds, each sale, purchase and expense at its own day\'s rate, as on each branch\'s VAT return (boxes 100, 200 and 210). Returns are taken off the sales. The credit carried in from the last return (box 310) is not taken off here.',
          'بالليرة اللبنانية، كل بيع وشراء ومصروف بسعر يومه، كما في التصريح الضريبي لكل فرع (الخانات 100 و200 و210). تُطرح المرتجعات من المبيعات. لا يُطرح هنا الرصيد المدوّر من التصريح السابق (الخانة 310).',
        ),
        style: const TextStyle(fontSize: 12, color: Tokens.muted, height: 1.5),
      ),
      const SizedBox(height: 8),
      Text(
        context.tr(
          'Amounts before VAT are column 1 of each branch\'s declaration (form Q1-2), in whole pounds: sales less returns, split by how each line is taxed, and every purchase received and expense recorded in the period, with VAT or without.',
          'المبالغ قبل الضريبة هي العمود 1 من التصريح الدوري لكل فرع (ق1-2)، بالليرة من دون كسور: المبيعات ناقص المرتجعات موزعة حسب ضريبة كل سطر، وكل شراء مستلم ومصروف مسجل في الفترة، عليه ضريبة أو لا.',
        ),
        style: const TextStyle(fontSize: 12, color: Tokens.muted, height: 1.5),
      ),
    ]);
  }
}

String _chartTitle(BuildContext context, ChartStep step) => switch (step) {
      ChartStep.hour => context.tr('Sales by hour', 'المبيعات حسب الساعة'),
      ChartStep.week => context.tr('Sales by week', 'المبيعات حسب الأسبوع'),
      ChartStep.day => context.tr('Sales by day', 'المبيعات حسب اليوم'),
    };

/// Branch colours, in a fixed order that stays apart for colour-blind eyes too. A branch keeps its colour by its place in the list.
const branchColors = [
  Color(0xFF257DE0), Color(0xFFF47230), Color(0xFF00B894), Color(0xFFF2A600),
  Color(0xFFEE7FAC), Color(0xFF008A17), Color(0xFF6A4CE2), Color(0xFFEC4647),
];
const _otherColor = Color(0xFF9AA7C8);
Color _colorOf(ChartSeries s) => s.slot < 0 ? _otherColor : branchColors[s.slot % branchColors.length];

/// The smallest round step (1, 2, 2.5 or 5 times a power of ten) that covers the tallest bar in at most five gridlines.
({double step, int n}) niceScale(double max) {
  if (!(max > 0)) return (step: 1, n: 4);
  for (var p = math.pow(10, (math.log(max / 5) / math.ln10).floor()).toDouble();; p *= 10) {
    for (final m in const [1, 2, 2.5, 5]) {
      final n = (max / (m * p) - 1e-9).ceil();
      if (n <= 5) return (step: m * p, n: math.max(n, 1));
    }
  }
}

String _compact(double v) => NumberFormat.compact(locale: 'en').format(v);

/// Sales over the period, each bar stacked by branch. Tapping a bar shows its figures branch by branch.
class SalesChartCard extends StatefulWidget {
  const SalesChartCard({super.key, required this.chart, required this.group});
  final SalesChart chart;
  final ChartGroup group;

  @override
  State<SalesChartCard> createState() => _SalesChartCardState();
}

class _SalesChartCardState extends State<SalesChartCard> {
  int? picked;

  static String _two(int h) => h < 10 ? '0$h' : '$h';

  /// Bar [c]'s pieces, top to bottom (the first branch at the bottom), [gap] apart, scaled so [top] fills [height].
  static List<Widget> _stack(ChartGroup g, int c, double top, double height, double gap) {
    final pieces = [for (final s in g.series.reversed) if (s.values[c] > 0) s];
    return [
      for (final (k, s) in pieces.indexed) ...[
        Container(
          height: math.max(1.0, s.values[c] / top * height - (k < pieces.length - 1 ? gap : 0)),
          color: _colorOf(s),
        ),
        if (k < pieces.length - 1) SizedBox(height: gap),
      ],
    ];
  }

  /// The same digits as under the bars, in Arabic too.
  static String _latin(String s) => s.replaceAllMapped(RegExp('[\u0660-\u0669]'), (m) => '${m[0]!.codeUnitAt(0) - 0x0660}');

  String _name(BuildContext context, ChartBucket b) {
    final locale = Localizations.localeOf(context).languageCode;
    return _latin(switch (widget.chart.step) {
      ChartStep.hour => '${_two(b.hour!)}:00–${_two((b.hour! + 1) % 24)}:00',
      ChartStep.day => DateFormat('EEE d MMM', locale).format(b.from),
      ChartStep.week =>
        '${DateFormat('d MMM', locale).format(b.from)} – ${DateFormat('d MMM', locale).format(DateTime(b.end.year, b.end.month, b.end.day - 1))}',
    });
  }

  /// The words under bar [i], or null for none: every bar up to 8, every other one up to 14, else the 1st and 15th of each month.
  String? _tick(BuildContext context, int i) {
    final chart = widget.chart, n = chart.buckets.length, b = chart.buckets[i];
    final locale = Localizations.localeOf(context).languageCode;
    switch (chart.step) {
      case ChartStep.hour:
        return i % (n > 14 ? 3 : 2) == 0 ? _two(b.hour!) : null;
      case ChartStep.day:
        if (n <= 8) return context.isArabic ? '${b.from.day}' : '${DateFormat('E', locale).format(b.from)}\n${b.from.day}';
        if (n <= 14) return i.isEven ? '${b.from.day}' : null;
        final d = b.from.day;
        return d == 1 ? _latin(DateFormat('d MMM', locale).format(b.from)) : (d == 15 ? '15' : null);
      case ChartStep.week:
        return i % (n / 5).ceil() == 0 ? _latin(DateFormat('d MMM', locale).format(b.from)) : null;
    }
  }

  @override
  Widget build(BuildContext context) {
    final chart = widget.chart, g = widget.group, totals = g.totals, best = g.best, cur = g.currency.notation;
    final n = chart.buckets.length;
    final box = BoxDecoration(color: Colors.white, borderRadius: BorderRadius.circular(12), border: Border.all(color: Tokens.border));
    if (best == null) {
      return Container(
        padding: const EdgeInsets.symmetric(vertical: 28, horizontal: 14),
        decoration: box,
        child: Center(child: Text(context.tr('No sales in this period.', 'لا مبيعات في هذه الفترة.'), style: const TextStyle(color: Tokens.muted))),
      );
    }
    final scale = niceScale(totals.fold(0.0, math.max));
    final top = scale.step * scale.n;
    const plotH = 150.0, gap = 2.0;
    final barWidth = n > 40 ? 0.8 : 0.72;
    final muted = const TextStyle(fontSize: 11, color: Tokens.muted);
    final i = picked;

    final plot = TweenAnimationBuilder<double>(
      tween: Tween(begin: 0, end: 1),
      duration: Motion.scaled(context, const Duration(milliseconds: 700)),
      curve: Motion.enter,
      builder: (context, t, _) => Row(crossAxisAlignment: CrossAxisAlignment.start, children: [
        SizedBox(
          width: 34,
          height: plotH,
          child: Stack(clipBehavior: Clip.none, children: [
            for (var k = 0; k <= scale.n; k++)
              Positioned(
                right: 6,
                bottom: k / scale.n * plotH - 6,
                child: Text(_compact(scale.step * k), style: muted.copyWith(fontSize: 10.5)),
              ),
          ]),
        ),
        Expanded(
          child: SizedBox(
            height: plotH,
            child: Stack(children: [
              for (var k = 0; k <= scale.n; k++)
                Positioned(left: 0, right: 0, bottom: k / scale.n * plotH - (k == scale.n ? 1 : 0), child: Container(height: 1, color: Tokens.border)),
              Row(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
                for (var c = 0; c < n; c++)
                  Expanded(
                    child: Semantics(
                      button: true,
                      label: '${_name(context, chart.buckets[c])}: ${money(totals[c], cur)}',
                      child: GestureDetector(
                        behavior: HitTestBehavior.opaque,
                        onTap: () => setState(() => picked = picked == c ? null : c),
                        child: Container(
                          decoration: BoxDecoration(color: i == c ? Tokens.canvas : null, borderRadius: BorderRadius.circular(3)),
                          alignment: Alignment.bottomCenter,
                          child: totals[c] <= 0
                              ? null
                              : FractionallySizedBox(
                                  widthFactor: barWidth,
                                  child: ClipRRect(
                                    borderRadius: const BorderRadius.vertical(top: Radius.circular(3)),
                                    child: Column(mainAxisSize: MainAxisSize.min, children: _stack(g, c, top, plotH * t, gap)),
                                  ),
                                ),
                        ),
                      ),
                    ),
                  ),
              ]),
            ]),
          ),
        ),
      ]),
    );

    final ticks = Padding(
      padding: const EdgeInsetsDirectional.only(start: 34),
      child: Row(crossAxisAlignment: CrossAxisAlignment.start, children: [
        for (var c = 0; c < n; c++)
          Expanded(
            child: SizedBox(
              height: chart.step == ChartStep.day && n <= 8 && !context.isArabic ? 30 : 16,
              child: OverflowBox(
                maxWidth: 80,
                alignment: Alignment.topCenter,
                child: Text(_tick(context, c) ?? '', textAlign: TextAlign.center, softWrap: false, style: muted.copyWith(height: 1.3)),
              ),
            ),
          ),
      ]),
    );

    final many = g.series.length > 1;
    String nameOf(ChartSeries s) => s.name ?? context.tr('Other branches', 'فروع أخرى');
    final detail = i == null
        ? Text(
            '${switch (chart.step) {
              ChartStep.hour => context.tr('Busiest hour: ', 'أكثر ساعة بيعاً: '),
              ChartStep.week => context.tr('Best week: ', 'أفضل أسبوع: '),
              ChartStep.day => context.tr('Best day: ', 'أفضل يوم: '),
            }}${_name(context, chart.buckets[best])}${context.isArabic ? '، ' : ', '}${money(totals[best], cur)}',
            style: const TextStyle(fontSize: 13, color: Tokens.muted),
          )
        : Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
            Text(_name(context, chart.buckets[i]), style: const TextStyle(fontSize: 13, fontWeight: FontWeight.w700)),
            const SizedBox(height: 4),
            if (many)
              for (final s in g.series)
                if (s.values[i] > 0)
                  Padding(
                    padding: const EdgeInsets.symmetric(vertical: 2),
                    child: Row(children: [
                      Container(width: 9, height: 9, decoration: BoxDecoration(color: _colorOf(s), borderRadius: BorderRadius.circular(2))),
                      const SizedBox(width: 6),
                      Expanded(child: Text(nameOf(s), style: const TextStyle(fontSize: 13, color: Tokens.muted))),
                      Text(money(s.values[i], cur), style: const TextStyle(fontSize: 13)),
                    ]),
                  ),
            Padding(
              padding: const EdgeInsets.only(top: 2),
              child: Row(children: [
                Expanded(
                    child: Text(many ? context.tr('All branches', 'كل الفروع') : context.tr('Sales', 'المبيعات'),
                        style: const TextStyle(fontSize: 13, fontWeight: FontWeight.w600))),
                Text(money(totals[i], cur), style: const TextStyle(fontSize: 13, fontWeight: FontWeight.w700)),
              ]),
            ),
          ]);

    return Container(
      padding: const EdgeInsets.fromLTRB(12, 16, 14, 12),
      decoration: box,
      child: Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
        // Oldest on the left in both languages, as on the website.
        Directionality(textDirection: TextDirection.ltr, child: Column(children: [plot, const SizedBox(height: 6), ticks])),
        if (many) ...[
          const SizedBox(height: 10),
          Wrap(spacing: 14, runSpacing: 6, children: [
            for (final s in g.series)
              Row(mainAxisSize: MainAxisSize.min, children: [
                Container(width: 11, height: 11, decoration: BoxDecoration(color: _colorOf(s), borderRadius: BorderRadius.circular(3))),
                const SizedBox(width: 6),
                Text(nameOf(s), style: const TextStyle(fontSize: 12.5, color: Tokens.muted)),
              ]),
          ]),
        ],
        const SizedBox(height: 10),
        const Divider(height: 1, color: Tokens.border),
        const SizedBox(height: 10),
        detail,
        if (i == null)
          Padding(
            padding: const EdgeInsets.only(top: 4),
            child: Text(context.tr('Tap a bar to see each branch.', 'اضغط على عمود لترى كل فرع.'), style: const TextStyle(fontSize: 12, color: Tokens.muted)),
          ),
      ]),
    );
  }
}
