import 'package:coduo_admin/main.dart';
import 'package:coduo_admin/state/session.dart';
import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';

/// The page's own vertical list (text fields have scrollables of their own).
final page = find.byWidgetPredicate((w) => w is Scrollable && w.axisDirection == AxisDirection.down).first;

/// A filter chip by its name; some also show a count ("Menu only 1").
Finder chip(String label) => find.byWidgetPredicate((w) => w is ChoiceChip && w.label is Text && RegExp('^${RegExp.escape(label)}(  \\d+)?\$').hasMatch((w.label as Text).data ?? ''));

/// The app on a phone-sized screen, at the sign-in page.
Future<void> startApp(WidgetTester tester, Session session) async {
  tester.view.physicalSize = const Size(1170, 2532);
  tester.view.devicePixelRatio = 3;
  addTearDown(tester.view.reset);
  await tester.pumpWidget(AdminApp(session: session));
  await tester.pumpAndSettle();
}

Future<void> signIn(WidgetTester tester) async {
  await tester.enterText(find.widgetWithText(TextField, 'Username'), 'owner');
  await tester.enterText(find.widgetWithText(TextField, 'Password'), 'correct-horse-battery');
  await tester.tap(find.widgetWithText(FilledButton, 'Sign in'));
  await tester.pumpAndSettle();
}

/// Scrolls to it, taps it and waits for what it opens.
Future<void> press(WidgetTester tester, Finder what) async {
  await tester.ensureVisible(what);
  await tester.pumpAndSettle();
  await tester.tap(what);
  await tester.pumpAndSettle();
}

/// Done typing: the keyboard closes (a focused field would pull the list back to itself).
Future<void> doneTyping(WidgetTester tester) async {
  await tester.testTextInput.receiveAction(TextInputAction.done);
  await tester.pumpAndSettle();
}

/// Lets the message at the bottom go: it covers the last button of a page for a few seconds.
Future<void> toastGone(WidgetTester tester) async {
  await tester.pump(const Duration(seconds: 6));
  await tester.pumpAndSettle();
}

/// The "+" of the tab bar, then one line of its sheet.
Future<void> add(WidgetTester tester, String what) async {
  await tester.tap(find.byTooltip('Add'));
  await tester.pumpAndSettle();
  await tester.tap(find.text(what));
  await tester.pumpAndSettle();
}
