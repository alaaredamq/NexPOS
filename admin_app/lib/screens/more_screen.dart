import 'package:flutter/material.dart';
import 'package:provider/provider.dart';

import '../api/models.dart';
import '../state/appearance.dart';
import '../state/session.dart';
import '../theme.dart';
import '../util/format.dart';
import '../widgets/common.dart';
import '../widgets/console.dart';
import '../widgets/fx.dart';
import 'demos_screen.dart';
import 'licences_screen.dart';
import 'menus_screen.dart';

/// The lists that cover every client at once (demo requests, online menus, licences), then the app itself: its look, your account
/// and signing out.
class MoreScreen extends StatelessWidget {
  const MoreScreen({super.key});

  @override
  Widget build(BuildContext context) {
    final session = context.watch<Session>();
    return Scaffold(
      appBar: const ConsoleAppBar(title: 'More'),
      body: PageList(
        bottomPadding: 24,
        children: [
          SectionCard(
            title: 'All clients together',
            children: [
              ListenableBuilder(
                listenable: session.demos,
                builder: (context, _) => HubRow(
                  icon: Icons.waving_hand_outlined,
                  title: 'Demo requests',
                  status: session.demos.open == 0 ? 'Shops that ask from the website' : '${session.demos.open} to call back',
                  pill: session.demos.unseen > 0 ? Pill('${session.demos.unseen} new', tone: Tone.ok) : null,
                  onTap: () => openPage<void>(context, const DemosScreen()),
                ),
              ),
              HubRow(
                icon: Icons.restaurant_menu,
                title: 'Online menus',
                status: 'See or fill in a client\'s menu, import from Excel',
                onTap: () => openPage<void>(context, const MenusScreen()),
              ),
              HubRow(
                icon: Icons.key_outlined,
                title: 'Licences',
                status: 'Every POS key: ending, not linked, all',
                onTap: () => openPage<void>(context, const LicencesScreen()),
              ),
            ],
          ),
          const _AppearanceCard(),
          SectionCard(
            title: 'Your account',
            children: [
              HubRow(
                icon: Icons.person_outline,
                title: session.me?.username ?? 'Account',
                status: 'Signed-in devices and cloud address',
                onTap: () => openPage<void>(context, const AccountScreen()),
              ),
              HubRow(
                icon: Icons.open_in_browser,
                title: 'Open the console',
                status: 'The same, in the browser',
                onTap: () => openUrl(context, '${session.cloudUrl}/console'),
              ),
              HubRow(
                icon: Icons.logout,
                color: Tokens.bad,
                title: 'Sign out',
                onTap: () async {
                  if (await confirm(context, title: 'Sign out?', message: 'You will need your username and password to sign in again.', yes: 'Sign out')) {
                    if (context.mounted) await context.read<Session>().signOut();
                  }
                },
              ),
            ],
          ),
          Center(child: Text('CODUO ADMIN 1.1', style: monoCaps(size: 10.5, color: Tokens.muted, spacing: 2))),
        ],
      ),
    );
  }
}

/// Who is signed in, on which devices (sign a lost phone out), and which cloud the app talks to.
class AccountScreen extends StatelessWidget {
  const AccountScreen({super.key});

  @override
  Widget build(BuildContext context) {
    final session = context.watch<Session>();
    final me = session.me;
    return Scaffold(
      appBar: AppBar(title: const Text('Account')),
      body: Loader<List<SessionInfo>>(
        load: (api) => api.sessions(),
        builder: (context, sessions, reload) => PageList(
          bottomPadding: 24,
          children: [
            _Who(username: me?.username ?? ''),
            SectionCard(
              title: 'Devices signed in',
              children: [
                const MutedText('Each phone or app signed in to your admin account. Sign out one you lost or no longer use.', size: 13),
                const SizedBox(height: 6),
                for (final s in sessions)
                  ListTile(
                    contentPadding: EdgeInsets.zero,
                    leading: Icon(
                      s.current ? Icons.smartphone : Icons.devices_other,
                      color: s.current ? Tokens.accent : Tokens.muted,
                      shadows: s.current ? [Shadow(color: Tokens.accent, blurRadius: 10)] : null,
                    ),
                    title: Text(s.deviceName ?? 'Unnamed device', style: const TextStyle(fontWeight: FontWeight.w600)),
                    subtitle: Text([if (s.current) 'this device', 'used ${ago(s.lastUsedAt ?? s.createdAt)}', 'until ${formatDay(s.expiresAt)}'].join(' · ')),
                    trailing: s.current
                        ? null
                        : TextButton(
                            onPressed: () async {
                              final api = context.read<Session>().api;
                              if (!await confirm(context, title: 'Sign this device out?', message: '${s.deviceName ?? 'It'} must sign in again to open anything.', yes: 'Sign out', danger: true)) {
                                return;
                              }
                              if (context.mounted) await act(context, () => api.revokeSession(s.id), done: 'Signed out');
                            },
                            child: const Text('Sign out'),
                          ),
                  ),
              ],
            ),
            SectionCard(
              title: 'Settings',
              children: [
                InfoRow('Cloud', session.cloudUrl),
                InfoRow('Currency', me?.currency ?? ''),
                InfoRow('Time zone', me?.timeZone ?? ''),
              ],
            ),
          ],
        ),
      ),
    );
  }
}

/// Who is signed in, like the foot of the console's rail: the logo (its eyes follow your finger), the initial in a teal-and-blue
/// ring with a green "online" dot, and the name.
class _Who extends StatelessWidget {
  const _Who({required this.username});
  final String username;

  @override
  Widget build(BuildContext context) {
    return Glass(
      padding: const EdgeInsets.fromLTRB(14, 14, 18, 14),
      glow: Tokens.navy,
      child: Row(
        children: [
          const CloudMark(size: 58),
          const SizedBox(width: 10),
          Expanded(
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Text(
                  'Coduo',
                  style: TextStyle(fontSize: 18, fontWeight: FontWeight.w600, color: Tokens.hi, height: 1.1),
                ),
                Text(
                  'CLOUD',
                  style: monoCaps(
                    size: 10.5,
                    color: Tokens.accent,
                    spacing: 3.4,
                  ).copyWith(shadows: [Shadow(color: Tokens.accent.withAlpha(0x99), blurRadius: 12)]),
                ),
              ],
            ),
          ),
          Column(
            crossAxisAlignment: CrossAxisAlignment.end,
            children: [
              Text(
                username,
                style: TextStyle(color: Tokens.hi, fontWeight: FontWeight.w500),
              ),
              Text('Provider', style: TextStyle(color: Tokens.rail, fontSize: 12)),
            ],
          ),
          const SizedBox(width: 10),
          _Avatar(letter: username.isEmpty ? '?' : username[0].toUpperCase()),
        ],
      ),
    );
  }
}

class _Avatar extends StatelessWidget {
  const _Avatar({required this.letter});
  final String letter;

  @override
  Widget build(BuildContext context) {
    return SizedBox.square(
      dimension: 40,
      child: Stack(
        clipBehavior: Clip.none,
        children: [
          Container(
            padding: const EdgeInsets.all(2),
            decoration: BoxDecoration(
              shape: BoxShape.circle,
              gradient: SweepGradient(colors: [Tokens.accent, Tokens.navy, Tokens.accent]),
            ),
            child: Container(
              alignment: Alignment.center,
              decoration: BoxDecoration(shape: BoxShape.circle, color: Tokens.paper),
              child: Text(
                letter,
                style: TextStyle(color: Tokens.hi, fontWeight: FontWeight.w700, fontSize: 15),
              ),
            ),
          ),
          Positioned(
            right: -1,
            bottom: -1,
            child: Container(
              width: 12,
              height: 12,
              decoration: BoxDecoration(
                shape: BoxShape.circle,
                color: Tokens.ok,
                border: Border.all(color: Tokens.paper, width: 2),
                boxShadow: [BoxShadow(color: Tokens.ok, blurRadius: 8)],
              ),
            ),
          ),
        ],
      ),
    );
  }
}

/// Light or dark: the phone's own setting (System), or one picked here and kept on this phone. The new theme spreads out from
/// where you tap, as in the console.
class _AppearanceCard extends StatelessWidget {
  const _AppearanceCard();

  @override
  Widget build(BuildContext context) {
    final appearance = context.watch<Appearance>();
    return SectionCard(
      title: 'Appearance',
      icon: Icons.contrast,
      children: [
        Row(
          children: [
            for (final (mode, icon, label) in [
              (AppearanceMode.system, Icons.brightness_auto_outlined, 'System'),
              (AppearanceMode.light, Icons.light_mode_outlined, 'Light'),
              (AppearanceMode.dark, Icons.dark_mode_outlined, 'Dark'),
            ]) ...[
              if (mode != AppearanceMode.system) const SizedBox(width: 8),
              Expanded(
                child: _ModeButton(
                  icon: icon,
                  label: label,
                  selected: appearance.mode == mode,
                  onPick: (at) => appearance.set(mode, from: at),
                ),
              ),
            ],
          ],
        ),
        const SizedBox(height: 10),
        MutedText(
          appearance.mode == AppearanceMode.system ? 'Follows your phone: light by day, dark at night if your phone switches.' : 'Kept on this phone.',
          size: 12.5,
        ),
      ],
    );
  }
}

class _ModeButton extends StatelessWidget {
  const _ModeButton({required this.icon, required this.label, required this.selected, required this.onPick});
  final IconData icon;
  final String label;
  final bool selected;
  final ValueChanged<Offset> onPick;

  @override
  Widget build(BuildContext context) {
    final r = BorderRadius.circular(14);
    return Semantics(
      button: true,
      selected: selected,
      child: GestureDetector(
        behavior: HitTestBehavior.opaque,
        onTapUp: (d) => onPick(d.globalPosition),
        child: AnimatedContainer(
          duration: const Duration(milliseconds: 300),
          curve: Tokens.ease,
          padding: const EdgeInsets.symmetric(vertical: 12),
          decoration: BoxDecoration(
            borderRadius: r,
            color: selected ? null : Tokens.noneBg,
            gradient: selected
                ? LinearGradient(begin: Alignment.topCenter, end: Alignment.bottomCenter, colors: [Tokens.accent.withAlpha(0x2E), Tokens.navy.withAlpha(0x14)])
                : null,
            border: Border.all(color: selected ? Tokens.accent : Tokens.line, width: selected ? 1.4 : 1),
          ),
          child: Column(
            children: [
              Icon(icon, size: 22, color: selected ? Tokens.accent : Tokens.ink2),
              const SizedBox(height: 6),
              Text(
                label,
                style: TextStyle(fontSize: 13, fontWeight: selected ? FontWeight.w600 : FontWeight.w500, color: selected ? Tokens.hi : Tokens.ink2),
              ),
            ],
          ),
        ),
      ),
    );
  }
}
