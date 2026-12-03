import 'package:flutter/material.dart';
import 'package:provider/provider.dart';

import '../state/session.dart';
import '../theme.dart';
import '../widgets/console.dart';
import '../widgets/fx.dart';

import 'clients_screen.dart';
import 'finance_screen.dart';
import 'licences_screen.dart';
import 'more_screen.dart';
import 'overview_screen.dart';

/// The five sections, like the console's rail: Overview, Clients, Finance, Licences, More. The rail is a floating glass bar here,
/// and a section fades up into place when you switch to it.
class HomeScreen extends StatefulWidget {
  const HomeScreen({super.key});

  @override
  State<HomeScreen> createState() => HomeScreenState();
}

class HomeScreenState extends State<HomeScreen> with WidgetsBindingObserver, SingleTickerProviderStateMixin {
  static const _items = [
    ConsoleNavItem(Icons.dashboard_outlined, 'Overview'),
    ConsoleNavItem(Icons.storefront_outlined, 'Clients'),
    ConsoleNavItem(Icons.insights_outlined, 'Finance'),
    ConsoleNavItem(Icons.key_outlined, 'Licences'),
    ConsoleNavItem(Icons.more_horiz, 'More'),
  ];

  int _tab = 0;
  late final AnimationController _swap = AnimationController(vsync: this, duration: const Duration(milliseconds: 460), value: 1);
  late final Animation<double> _in = CurvedAnimation(parent: _swap, curve: Tokens.ease);

  @override
  void initState() {
    super.initState();
    WidgetsBinding.instance.addObserver(this);
  }

  @override
  void dispose() {
    WidgetsBinding.instance.removeObserver(this);
    _swap.dispose();
    super.dispose();
  }

  /// Back in the app after a while (the portal or another device may have changed things): every screen loads again.
  @override
  void didChangeAppLifecycleState(AppLifecycleState state) {
    if (state == AppLifecycleState.resumed) context.read<Session>().dataChanged();
  }

  /// Lets a section jump to another (the overview's "See all clients").
  void show(int tab) {
    if (tab == _tab) return;
    setState(() => _tab = tab);
    if (motionOn(context)) _swap.forward(from: 0);
  }

  @override
  Widget build(BuildContext context) {
    return Scaffold(
      body: AnimatedBuilder(
        animation: _in,
        builder: (context, child) => Opacity(
          opacity: _in.value.clamp(0.0, 1.0),
          child: Transform.translate(offset: Offset(0, 16 * (1 - _in.value)), child: child),
        ),
        child: IndexedStack(index: _tab, children: const [
          OverviewScreen(),
          ClientsScreen(),
          FinanceScreen(),
          LicencesScreen(),
          MoreScreen(),
        ]),
      ),
      bottomNavigationBar: ConsoleNavBar(selected: _tab, onSelect: show, items: _items),
    );
  }
}
