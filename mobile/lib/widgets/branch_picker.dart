import 'package:flutter/material.dart';
import 'package:provider/provider.dart';

import '../data/shop_data.dart';
import '../l10n.dart';
import '../screens/all_branches_screen.dart';
import '../state/session.dart';
import '../theme.dart';
import 'motion.dart';

/// For an admin with more than one branch: every branch at once, or one branch's own data. A branch this phone holds no key for is
/// marked; choosing it shows that branch locked, and its recovery code opens it once.
Future<void> showBranchPicker(BuildContext context) async {
  final session = context.read<Session>();
  final shop = context.read<ShopData>();
  final changes = context.read<ChangesController>();
  final navigator = Navigator.of(context);
  final chosen = await showModalBottomSheet<String>(
    context: context,
    showDragHandle: true,
    isScrollControlled: true,
    builder: (ctx) => SafeArea(
      child: ConstrainedBox(
        constraints: BoxConstraints(maxHeight: MediaQuery.of(ctx).size.height * 0.75),
        child: ListView(
          shrinkWrap: true,
          padding: const EdgeInsets.only(bottom: 12),
          children: [
            Padding(
              padding: const EdgeInsets.fromLTRB(20, 0, 20, 8),
              child: Text(ctx.tr('Branch', 'الفرع'), style: const TextStyle(fontSize: 18, fontWeight: FontWeight.w700)),
            ),
            ListTile(
              key: const Key('branch-all'),
              leading: const CircleAvatar(backgroundColor: Color(0xFFE1F0F1), foregroundColor: Tokens.primary, child: Icon(Icons.domain)),
              title: Text(ctx.tr('All branches', 'كل الفروع'), style: const TextStyle(fontWeight: FontWeight.w700)),
              subtitle: Text(ctx.tr('Every branch side by side, added up', 'كل الفروع جنبًا إلى جنب مع المجموع')),
              onTap: () => Navigator.pop(ctx, '*'),
            ),
            const Divider(height: 1, color: Tokens.border),
            for (final b in session.branches)
              ListTile(
                key: Key('branch-${b.id}'),
                leading: CircleAvatar(
                  backgroundColor: b.id == session.branchId ? Tokens.primary : const Color(0xFFE1F0F1),
                  foregroundColor: b.id == session.branchId ? Colors.white : Tokens.primary,
                  child: Text(b.number.toString().padLeft(2, '0'), style: const TextStyle(fontSize: 13, fontWeight: FontWeight.w700)),
                ),
                title: Text(b.name, style: const TextStyle(fontWeight: FontWeight.w700)),
                subtitle: shop.hasKeyFor(b.id) ? null : Text(ctx.tr('Needs its recovery code once', 'يحتاج رمز الاسترداد الخاص به مرة واحدة')),
                trailing: b.id == session.branchId ? const Icon(Icons.check, color: Tokens.primary) : null,
                onTap: () => Navigator.pop(ctx, b.id),
              ),
          ],
        ),
      ),
    ),
  );
  if (chosen == null) return;
  Haptics.tap();
  if (chosen == '*') {
    await navigator.push(MaterialPageRoute<void>(builder: (_) => const AllBranchesScreen()));
    return;
  }
  if (chosen == session.branchId) return;
  await session.switchBranch(chosen);
  changes.reset(); // the changes sent to the other branch are not this one's
  await changes.refresh();
}

/// "Beirut ▾" under the shop's name: which branch the screens show, and the way to another.
class BranchChip extends StatelessWidget {
  const BranchChip({super.key});

  @override
  Widget build(BuildContext context) {
    final session = context.watch<Session>();
    if (!session.multiBranch) return const SizedBox.shrink();
    return Padding(
      padding: const EdgeInsets.only(top: 6),
      child: Material(
        color: Colors.white,
        shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(999), side: const BorderSide(color: Tokens.border)),
        child: InkWell(
          key: const Key('branch-chip'),
          borderRadius: BorderRadius.circular(999),
          onTap: () => showBranchPicker(context),
          child: Padding(
            padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 6),
            child: Row(mainAxisSize: MainAxisSize.min, children: [
              const Icon(Icons.storefront_outlined, size: 16, color: Tokens.primary),
              const SizedBox(width: 6),
              Text(session.branch?.name ?? context.tr('Choose a branch', 'اختر فرعًا'),
                  style: const TextStyle(fontSize: 13, fontWeight: FontWeight.w700, color: Tokens.primary)),
              const SizedBox(width: 2),
              const Icon(Icons.expand_more, size: 18, color: Tokens.primary),
            ]),
          ),
        ),
      ),
    );
  }
}
