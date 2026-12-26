import 'dart:async';

import 'package:flutter/material.dart';
import 'package:provider/provider.dart';

import '../state/session.dart';
import '../theme.dart';
import '../widgets/common.dart';
import '../widgets/console.dart';
import '../widgets/fx.dart';

import 'clients_screen.dart';
import 'demos_screen.dart';
import 'finance_screen.dart';
import 'more_screen.dart';
import 'open.dart';
import 'overview_screen.dart';

/// The app's four sections, Home, Clients, Finance and More, in a floating glass bar with "+" in the middle for adding anything.
/// A section fades up into place when you switch to it, and the phone's back button returns to Home before it leaves the app.
class HomeScreen extends StatefulWidget {
  const HomeScreen({super.key});

  @override
  State<HomeScreen> createState() => HomeScreenState();
}

class HomeScreenState extends State<HomeScreen> with WidgetsBindingObserver, SingleTickerProviderStateMixin {
  static const home = 0, clients = 1, finance = 2, more = 3;

  static const _items = [
    ConsoleNavItem(Icons.home_outlined, 'Home'),
    ConsoleNavItem(Icons.storefront_outlined, 'Clients'),
    ConsoleNavItem(Icons.insights_outlined, 'Finance'),
    ConsoleNavItem(Icons.more_horiz, 'More'),
  ];

  /// How often the app asks for new demo requests while it is open.
  static const _demosEvery = Duration(seconds: 60);

  int _tab = home;
  late final Session _session = context.read<Session>();
  late final Timer _demos;
  late final AnimationController _swap = AnimationController(vsync: this, duration: const Duration(milliseconds: 460), value: 1);
  late final Animation<double> _in = CurvedAnimation(parent: _swap, curve: Tokens.ease);

  @override
  void initState() {
    super.initState();
    WidgetsBinding.instance.addObserver(this);
    _session.dataVersion.addListener(_checkDemos);
    _checkDemos();
    _demos = Timer.periodic(_demosEvery, (_) {
      final state = WidgetsBinding.instance.lifecycleState;
      if (state == null || state == AppLifecycleState.resumed) _checkDemos();
    });
  }

  @override
  void dispose() {
    WidgetsBinding.instance.removeObserver(this);
    _session.dataVersion.removeListener(_checkDemos);
    _demos.cancel();
    _swap.dispose();
    super.dispose();
  }

  /// Back in the app after a while (the console or another device may have changed things): every screen loads again.
  @override
  void didChangeAppLifecycleState(AppLifecycleState state) {
    if (state == AppLifecycleState.resumed) _session.dataChanged();
  }

  /// New demo requests are announced wherever you are in the app.
  Future<void> _checkDemos() async {
    if (!_session.signedIn) return;
    final news = await _session.demos.check(_session.api);
    if (news == null || !mounted) return;
    toast(context, news, action: ('Open', () => openPage<void>(context, const DemosScreen())));
  }

  /// Lets a section jump to another (Home's "All clients").
  void show(int tab) {
    if (tab == _tab) return;
    setState(() => _tab = tab);
    if (motionOn(context)) _swap.forward(from: 0);
  }

  @override
  Widget build(BuildContext context) {
    return PopScope(
      canPop: _tab == home,
      onPopInvokedWithResult: (popped, _) {
        if (!popped) show(home);
      },
      child: Scaffold(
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
            MoreScreen(),
          ]),
        ),
        bottomNavigationBar: ListenableBuilder(
          listenable: _session.demos,
          builder: (context, _) => ConsoleNavBar(
            selected: _tab,
            onSelect: show,
            items: _items,
            badges: {home: _session.demos.unseen},
            onAdd: () => showAddSheet(context),
          ),
        ),
      ),
    );
  }
}
