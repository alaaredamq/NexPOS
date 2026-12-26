import 'package:flutter/material.dart';
import 'package:provider/provider.dart';

import '../api/models.dart';
import '../state/session.dart';
import '../theme.dart';
import '../util/files.dart';
import '../util/format.dart';
import '../widgets/common.dart';
import '../widgets/console.dart';
import '../widgets/fx.dart';
import 'client_screen.dart';
import 'licence_screens.dart' show LicenceScreen;
import 'open.dart';
import 'payment_forms.dart';

/// Money in and out for a month (or year), the budget, the trend, renewals due and every line. Payments and expenses are
/// recorded with + in the tab bar.
class FinanceScreen extends StatefulWidget {
  const FinanceScreen({super.key});

  @override
  State<FinanceScreen> createState() => _FinanceScreenState();
}

class _FinanceScreenState extends State<FinanceScreen> {
  final _page = GlobalKey<LoaderState<FinanceSummary>>();

  /// `m=2026-11` or `y=2026`; null is this month.
  String? _period;
  FinanceSummary? _shown;

  /// What the lines at the bottom are narrowed to.
  String _find = '';
  bool _saving = false;

  void _go(String? period) {
    setState(() => _period = period);
    _page.currentState?.reload();
  }

  /// Every payment and expense of the period on screen, as a CSV file for Excel or the accountant.
  Future<void> _save() async {
    final api = context.read<Session>().api;
    setState(() => _saving = true);
    await act(context, () async {
      final file = await api.exportFinance(_shown?.query);
      final saved = await Files.save(file.name, file.bytes, 'text/csv');
      if (saved && mounted) toast(context, '${_shown?.label ?? 'Finance'} saved');
    });
    if (mounted) setState(() => _saving = false);
  }

  bool _found(FinanceLine l) {
    final q = _find.trim().toLowerCase();
    return q.isEmpty || '${l.who} ${l.details} ${l.note ?? ''}'.toLowerCase().contains(q);
  }

  String get _monthForBudget {
    final q = _shown?.query ?? '';
    if (q.startsWith('m=')) return q.substring(2);
    return monthKey(DateTime.now());
  }

  @override
  Widget build(BuildContext context) {
    final s = _shown;
    return Scaffold(
      appBar: ConsoleAppBar(
        title: 'Finance',
        actions: [
          IconButton(tooltip: 'Save as CSV', icon: const Icon(Icons.download_outlined), onPressed: s == null || _saving ? null : _save),
          IconButton(tooltip: 'Budget', icon: const Icon(Icons.savings_outlined), onPressed: () => openPage<void>(context, BudgetScreen(month: _monthForBudget))),
        ],
      ),
      body: Column(children: [
        // The period: previous / next, and month or the whole year, on a glass strip; the label slides when it changes.
        Padding(
          padding: const EdgeInsets.fromLTRB(16, 0, 16, 6),
          child: Glass(
            radius: 16,
            padding: const EdgeInsets.symmetric(horizontal: 4, vertical: 2),
            child: Row(children: [
              IconButton(tooltip: 'Earlier', onPressed: s?.previous == null ? null : () => _go(s!.previous), icon: const Icon(Icons.chevron_left)),
              Expanded(
                child: AnimatedSwitcher(
                  duration: Duration(milliseconds: motionOn(context) ? 320 : 0),
                  transitionBuilder: (child, a) => FadeTransition(
                    opacity: a,
                    child: SlideTransition(position: Tween(begin: const Offset(0, .35), end: Offset.zero).animate(a), child: child),
                  ),
                  child: Text(
                    s?.label ?? '',
                    key: ValueKey(s?.label),
                    textAlign: TextAlign.center,
                    style: TextStyle(fontSize: 16.5, fontWeight: FontWeight.w600, color: Tokens.hi),
                  ),
                ),
              ),
              IconButton(tooltip: 'Later', onPressed: s?.next == null ? null : () => _go(s!.next), icon: const Icon(Icons.chevron_right)),
              TextButton(
                onPressed: s == null
                    ? null
                    : () => _go(s.isYear ? 'm=${monthKey(DateTime.now())}' : 'y=${(s.query.length >= 6 ? s.query.substring(2, 6) : '${DateTime.now().year}')}'),
                child: Text(s?.isYear == true ? 'Month' : 'Year'),
              ),
            ]),
          ),
        ),
        Expanded(
          child: Loader<FinanceSummary>(
            key: _page,
            load: (api) async {
              final summary = await api.financeSummary(_period);
              if (mounted) setState(() => _shown = summary);
              return summary;
            },
            builder: (context, s, reload) => PageList(children: [
              TileRow(
                StatTile(label: 'Collected', amount: s.collected, color: Tokens.ok, note: _change(s.collectedChange)),
                StatTile(label: 'Spent', amount: s.spent, note: _change(s.spentChange)),
              ),
              TileRow(
                StatTile(
                  label: 'Profit',
                  amount: s.profit,
                  color: s.profit < 0 ? Tokens.bad : Tokens.hi,
                  note: s.marginPercent == null ? null : '${s.marginPercent}% of what came in',
                ),
                StatTile(label: 'Balance', amount: s.balance, color: Tokens.accent, note: '${s.payingClients} paying client${s.payingClients == 1 ? '' : 's'}'),
              ),
              if (s.attention.isNotEmpty)
                SectionCard(title: 'Needs you', edge: Tokens.warn, children: [
                  for (final a in s.attention) AttentionTile(a, onTap: attentionPage(a) == null ? null : () => openAttention(context, a)),
                ]),
              if (s.income != null || s.spending != null)
                SectionCard(title: 'Budget', children: [
                  if (s.income != null) _BudgetBar('Income target', s.income!, goodWhenFull: true),
                  if (s.spending != null) ...[const SizedBox(height: 12), _BudgetBar('Spending limit', s.spending!, goodWhenFull: false)],
                ]),
              if (s.trend.isNotEmpty) SectionCard(title: 'Last 12 months', children: [_Trend(s.trend)]),
              if (s.renewals.isNotEmpty)
                SectionCard(
                  title: 'Renewals due',
                  trailing: s.renewalsExpected > 0 ? Text('≈ ${context.money(s.renewalsExpected)}', style: const TextStyle(fontWeight: FontWeight.w700)) : null,
                  children: [
                    for (final r in s.renewals)
                      ListTile(
                        contentPadding: EdgeInsets.zero,
                        title: Text(r.name, style: const TextStyle(fontWeight: FontWeight.w600)),
                        subtitle: Text('${r.what} ${until(r.endsAt)} · ${formatDay(r.endsAt)}'),
                        trailing: r.lastPaid == null ? null : Text('last ${context.money(r.lastPaid!)}', style: TextStyle(color: Tokens.muted)),
                        onTap: () => openPage<void>(context, r.licenseId == null ? ClientScreen(clientId: r.clientId) : LicenceScreen(licenceId: r.licenseId!)),
                      ),
                  ],
                ),
              if (s.byPurpose.isNotEmpty) _ShareCard('Money in, by what it was for', s.byPurpose),
              if (s.byPayer.isNotEmpty) _ShareCard('Money in, by who paid', s.byPayer),
              if (s.byCategory.isNotEmpty) _ShareCard('Money out, by category', s.byCategory),
              SectionCard(title: 'Every payment and expense', children: [
                if (s.lines.isEmpty) const MutedText('Nothing in this period.'),
                if (s.lines.length > 5) ...[SearchBox(hint: 'Search name, details or note', onChanged: (v) => setState(() => _find = v)), const SizedBox(height: 4)],
                if (s.lines.length > 5 && !s.lines.any(_found)) const Padding(padding: EdgeInsets.only(top: 8), child: MutedText('No line matches.')),
                // A short list has no search box, so nothing typed for another month narrows it.
                for (final l in s.lines.length > 5 ? s.lines.where(_found) : s.lines)
                  ListTile(
                    contentPadding: EdgeInsets.zero,
                    leading: Container(
                      width: 36,
                      height: 36,
                      decoration: BoxDecoration(
                        shape: BoxShape.circle,
                        color: l.isPayment ? Tokens.okBg : Tokens.spend.withAlpha(0x24),
                        border: Border.all(color: (l.isPayment ? Tokens.ok : Tokens.spend).withValues(alpha: .35)),
                      ),
                      child: Icon(l.isPayment ? Icons.south_west : Icons.north_east, size: 18, color: l.isPayment ? Tokens.ok : Tokens.spend),
                    ),
                    title: Text(l.who, style: TextStyle(fontWeight: FontWeight.w600, color: Tokens.hi)),
                    subtitle: Text([formatDay(l.date), if (l.details.isNotEmpty) l.details, ?l.note].join(' · ')),
                    trailing: Text('${l.isPayment ? '+' : '-'}${context.money(l.amount)}',
                        style: TextStyle(
                          fontSize: 15,
                          fontWeight: FontWeight.w600,
                          color: l.isPayment ? Tokens.ok : Tokens.ink,
                          fontFeatures: const [FontFeature.tabularFigures()],
                        )),
                    onTap: () => openPage<bool>(context, l.isPayment ? PaymentFormScreen(paymentId: l.id, clientName: l.clientId == null ? null : l.who) : ExpenseFormScreen(expenseId: l.id)),
                  ),
              ]),
            ]),
          ),
        ),
      ]),
    );
  }

  static String? _change(String? change) => change == null ? null : '$change on the period before';
}

class _BudgetBar extends StatelessWidget {
  const _BudgetBar(this.label, this.use, {required this.goodWhenFull});
  final String label;
  final BudgetUse use;

  /// An income target is good when reached; a spending limit is bad when passed.
  final bool goodWhenFull;

  @override
  Widget build(BuildContext context) {
    final color = goodWhenFull ? (use.percent >= 100 ? Tokens.ok : Tokens.navy) : (use.over ? Tokens.bad : use.percent >= 85 ? Tokens.warn : Tokens.data);
    return Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
      Row(children: [
        Expanded(child: Text(label, style: const TextStyle(fontWeight: FontWeight.w600))),
        Text('${context.money(use.actual)} of ${context.money(use.planned)}', style: TextStyle(color: Tokens.muted)),
      ]),
      const SizedBox(height: 6),
      GlowBar(value: (use.percent / 100).clamp(0, 1).toDouble(), height: 10, color: color),
      const SizedBox(height: 4),
      Text(
        use.over ? '${context.money(-use.left)} over' : goodWhenFull ? '${context.money(use.left)} to go' : '${context.money(use.left)} left',
        style: TextStyle(color: use.over && !goodWhenFull ? Tokens.bad : Tokens.muted, fontSize: 12.5),
      ),
    ]);
  }
}

/// Twelve months of money in (green) and out (grey), side by side.
class _Trend extends StatelessWidget {
  const _Trend(this.months);
  final List<TrendMonth> months;

  @override
  Widget build(BuildContext context) {
    final most = months.fold<double>(1, (m, t) => [m, t.collected, t.spent].reduce((a, b) => a > b ? a : b));
    final n = months.length;
    return Column(children: [
      // The bars grow up from the axis, month after month.
      TweenAnimationBuilder<double>(
        tween: Tween(begin: 0, end: 1),
        duration: motionOn(context) ? const Duration(milliseconds: 1500) : Duration.zero,
        builder: (context, t, _) => SizedBox(
          height: 120,
          child: Row(crossAxisAlignment: CrossAxisAlignment.end, children: [
            for (var i = 0; i < n; i++)
              Expanded(
                child: Tooltip(
                  message: '${monthLabel(months[i].month)}: in ${context.money(months[i].collected)}, out ${context.money(months[i].spent)}',
                  child: Row(crossAxisAlignment: CrossAxisAlignment.end, children: [
                    Expanded(child: _bar(months[i].collected / most * _grow(t, i, n), Tokens.data, last: i == n - 1)),
                    const SizedBox(width: 1),
                    Expanded(child: _bar(months[i].spent / most * _grow(t, i, n), Tokens.spend, last: i == n - 1)),
                    const SizedBox(width: 3),
                  ]),
                ),
              ),
          ]),
        ),
      ),
      const SizedBox(height: 4),
      Row(children: [
        for (final t in months)
          Expanded(child: Text(monthLabel(t.month).substring(0, 1), textAlign: TextAlign.center, style: TextStyle(color: Tokens.muted, fontSize: 11))),
      ]),
      const SizedBox(height: 8),
      Row(children: [
        _Key(Tokens.data, 'In'),
        SizedBox(width: 14),
        _Key(Tokens.spend, 'Out'),
      ]),
    ]);
  }

  static double _grow(double t, int i, int n) => Tokens.ease.transform((t * 1.7 - i / n * .7).clamp(0.0, 1.0));

  /// One month's bar; the latest month's glows.
  Widget _bar(double share, Color color, {bool last = false}) => Container(
        height: share <= 0 ? 2 : 2 + 118 * share.clamp(0, 1),
        decoration: BoxDecoration(
          borderRadius: const BorderRadius.vertical(top: Radius.circular(3)),
          gradient: LinearGradient(begin: Alignment.topCenter, end: Alignment.bottomCenter, colors: [color, color.withValues(alpha: last ? .7 : .45)]),
          boxShadow: last ? [BoxShadow(color: color.withValues(alpha: .6), blurRadius: 10, spreadRadius: -3)] : null,
        ),
      );
}

class _Key extends StatelessWidget {
  const _Key(this.color, this.label);
  final Color color;
  final String label;

  @override
  Widget build(BuildContext context) => Row(mainAxisSize: MainAxisSize.min, children: [
        Container(width: 10, height: 10, decoration: BoxDecoration(color: color, borderRadius: BorderRadius.circular(2))),
        const SizedBox(width: 5),
        Text(label, style: TextStyle(color: Tokens.muted, fontSize: 12.5)),
      ]);
}

class _ShareCard extends StatelessWidget {
  const _ShareCard(this.title, this.rows);
  final String title;
  final List<ShareRow> rows;

  @override
  Widget build(BuildContext context) {
    final total = rows.fold<double>(0, (t, r) => t + r.amount);
    return SectionCard(title: title, children: [
      for (final r in rows.take(8))
        Padding(
          padding: const EdgeInsets.symmetric(vertical: 5),
          child: Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
            Row(children: [
              Expanded(child: Text(r.name, style: const TextStyle(fontWeight: FontWeight.w500))),
              Text(context.money(r.amount), style: const TextStyle(fontWeight: FontWeight.w700)),
            ]),
            const SizedBox(height: 4),
            GlowBar(value: total == 0 ? 0 : r.amount / total, height: 6, delay: .06 * rows.indexOf(r)),
          ]),
        ),
    ]);
  }
}
