import 'package:flutter/foundation.dart';

import '../api/admin_api.dart';
import '../api/models.dart';

/// Shops asking for a demo: how many wait to be called back and how many nobody opened yet (the badge). Asked every minute while
/// the app is open (HomeScreen), like the console's rail.
class DemoAlerts extends ChangeNotifier {
  /// Requests still to call back.
  int open = 0;

  /// Requests nobody opened yet, here or in the console.
  int unseen = 0;

  int? _latest;

  /// A cloud from before demo requests: it is not asked again.
  bool _none = false;

  /// Asks the cloud. Gives back what to announce when a new request came in since the last time, else null. Never throws: without a
  /// connection the numbers just stay.
  Future<String?> check(AdminApi api) async {
    if (_none) return null;
    final DemoList list;
    try {
      list = await api.demoRequests();
    } on ApiException catch (e) {
      _none = e.status == 404;
      return null;
    } on OfflineException {
      return null;
    }
    final before = _latest;
    _latest = list.latestId;
    _set(list.items.length, list.unseen);
    if (before == null || list.latestId <= before) return null;
    final fresh = list.items.where((d) => d.id > before && d.seenAt == null).toList();
    if (fresh.isEmpty) return null;
    if (fresh.length > 1) return '${fresh.length} new demo requests';
    return 'New demo request: ${[?fresh.first.name, fresh.first.business].join(', ')}';
  }

  /// The list was opened: the badge clears.
  void seen() => _set(open, 0);

  /// Signed out: nothing of this account is kept.
  void clear() {
    _latest = null;
    _none = false;
    _set(0, 0);
  }

  void _set(int open, int unseen) {
    if (open == this.open && unseen == this.unseen) return;
    this.open = open;
    this.unseen = unseen;
    notifyListeners();
  }
}
