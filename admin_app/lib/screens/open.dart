// Where things lead: the "Add" sheet, a new client, and the exact page each "needs you" item is about.
import 'package:flutter/material.dart';
import 'package:provider/provider.dart';

import '../api/models.dart';
import '../state/session.dart';
import '../widgets/common.dart';
import 'client_form.dart';
import 'client_pages.dart';
import 'client_screen.dart';
import 'licence_screens.dart';
import 'licences_screen.dart';
import 'payment_forms.dart';
import 'site_screen.dart';

/// The page a "needs you" item is about: the licence to renew, the branch, the client's payments, or the client.
Widget? attentionPage(Attention a) {
  if (a.renewLicenceId case final id?) return IssueLicenceScreen(renewId: id);
  if (a.siteId case final id?) return SiteScreen(siteId: id);
  if (a.clientId case final id?) return a.isPayments ? ClientPaymentsScreen(clientId: id) : ClientScreen(clientId: id);
  if (a.isLicence) return LicencesScreen(show: a.licenceList ?? 'attention');
  return null;
}

Future<void> openAttention(BuildContext context, Attention a) async {
  final page = attentionPage(a);
  if (page != null) await openPage<void>(context, page);
}

/// "+" in the tab bar: everything that can be added, from anywhere in the app.
Future<void> showAddSheet(BuildContext context) async {
  final what = await pickAction(
    context,
    const [
      ('payment', Icons.south_west, 'Payment', 'Money in: from a client, or other income'),
      ('expense', Icons.north_east, 'Expense', 'Money out'),
      ('client', Icons.storefront_outlined, 'New client', 'A shop that bought the POS, Online or a menu'),
      ('key', Icons.key_outlined, 'Licence key', 'Sign a key for a shop PC, with the passphrase'),
      ('record', Icons.content_paste, 'Key issued elsewhere', 'Paste a key you already gave to a shop'),
    ],
    title: 'Add',
  );
  if (!context.mounted) return;
  switch (what) {
    case 'payment':
      await openPage<bool>(context, const PaymentFormScreen());
    case 'expense':
      await openPage<bool>(context, const ExpenseFormScreen());
    case 'client':
      await newClient(context);
    case 'key':
      await openPage<bool>(context, const IssueLicenceScreen());
    case 'record':
      await openPage<bool>(context, const RecordLicenceScreen());
  }
}

/// Adds a client and opens their page. From a demo request, that request is done: the shop bought.
Future<void> newClient(BuildContext context, {DemoRequest? from}) async {
  final id = await openPage<int>(context, NewClientScreen(from: from));
  if (id == null || !context.mounted) return;
  if (from != null && !from.done) {
    final api = context.read<Session>().api;
    await act(context, () => api.setDemoDone(from.id, true));
    if (!context.mounted) return;
  }
  await openPage<void>(context, ClientScreen(clientId: id));
}
