import 'package:intl/intl.dart';

/// Whether a text reads from the right (Arabic).
bool isRtl(String text) => Bidi.detectRtlDirectionality(text);

/// "1 item", "3 items"; with [many] when it is not just an s.
String plural(int n, String one, [String? many]) => '${NumberFormat('#,##0', 'en_US').format(n)} ${n == 1 ? one : many ?? '${one}s'}';

/// "$1,650" or "$12.50": whole amounts without decimals, the rest with two.
String formatMoney(double amount, String currency) {
  final whole = amount == amount.roundToDouble();
  final number = NumberFormat(whole ? '#,##0' : '#,##0.00', 'en_US').format(amount.abs());
  return '${amount < 0 ? '-' : ''}$currency$number';
}

/// "24 Nov 2026".
String formatDay(DateTime? d) => d == null ? '' : DateFormat('d MMM yyyy', 'en_US').format(d);

/// "24 Nov 2026, 14:05".
String formatTime(DateTime? d) => d == null ? '' : DateFormat('d MMM yyyy, HH:mm', 'en_US').format(d);

/// "just now", "5 min ago", "3 h ago", "2 days ago", else the day.
String ago(DateTime? d, {DateTime? now}) {
  if (d == null) return 'never';
  final span = (now ?? DateTime.now()).difference(d);
  if (span.inMinutes < 1) return 'just now';
  if (span.inMinutes < 60) return '${span.inMinutes} min ago';
  if (span.inHours < 24) return '${span.inHours} h ago';
  if (span.inDays < 14) return '${span.inDays} day${span.inDays == 1 ? '' : 's'} ago';
  return formatDay(d);
}

/// "in 29 days", "today", "3 days ago".
String until(DateTime? d, {DateTime? now}) {
  if (d == null) return '';
  final today = now ?? DateTime.now();
  // Counted in UTC, where every day has 24 hours: a clock change on the way (summer time) would lose a day.
  final days = DateTime.utc(d.year, d.month, d.day).difference(DateTime.utc(today.year, today.month, today.day)).inDays;
  if (days == 0) return 'today';
  if (days == 1) return 'tomorrow';
  if (days == -1) return 'yesterday';
  return days > 0 ? 'in $days days' : '${-days} days ago';
}

/// The day only (midnight, local), so days compare as days.
DateTime dayOf(DateTime d) => DateTime(d.year, d.month, d.day);

/// [months] months after [d], clamped to the month's end: 31 Jan + 1 → 28 Feb.
DateTime addMonths(DateTime d, int months) {
  final first = DateTime(d.year, d.month + months, 1);
  final last = DateTime(first.year, first.month + 1, 0).day;
  return DateTime(first.year, first.month, d.day < last ? d.day : last);
}

/// The time between two days, counted the way people pay: "1 year 2 months", "3 months 4 days", "12 days". Order does not matter.
String span(DateTime a, DateTime b) {
  var from = dayOf(a), to = dayOf(b);
  if (from.isAfter(to)) (from, to) = (to, from);
  var months = (to.year - from.year) * 12 + to.month - from.month;
  if (to.day < from.day) months--;
  if (!addMonths(from, months + 1).isAfter(to)) months++; // 31 Jan to 28 Feb is a whole month
  final days = (to.difference(addMonths(from, months)).inHours / 24).round(); // a day can be 23 or 25 hours
  String n(int v, String one) => '$v $one${v == 1 ? '' : 's'}';
  final parts = [if (months >= 12) n(months ~/ 12, 'year'), if (months % 12 > 0) n(months % 12, 'month'), if (days > 0) n(days, 'day')];
  return parts.isEmpty ? '0 days' : parts.join(' ');
}

/// "2026-11" as "November 2026".
String monthLabel(String yyyyMm) {
  final d = DateTime.tryParse('$yyyyMm-01');
  return d == null ? yyyyMm : DateFormat('MMMM yyyy', 'en_US').format(d);
}

String monthKey(DateTime d) => '${d.year.toString().padLeft(4, '0')}-${d.month.toString().padLeft(2, '0')}';

/// Parses what a person typed as an amount: "1,200", "12.5", " 40 ".
double? parseAmount(String text) {
  final t = text.trim().replaceAll(',', '').replaceAll(' ', '');
  if (t.isEmpty) return null;
  final v = double.tryParse(t);
  return v == null || v.isNaN || v.isInfinite ? null : v;
}

/// A phone number as WhatsApp wants it: digits with the country code. A Lebanese number is often written without one ("03 123 456",
/// "70 555 111"); such a number is Lebanon's. Null when it holds no number.
String? whatsAppNumber(String phone) {
  final international = phone.trim().startsWith('+');
  var digits = phone.replaceAll(RegExp(r'[^0-9]'), '');
  if (international) return digits.isEmpty ? null : digits;
  if (digits.startsWith('00')) return digits.length > 4 ? digits.substring(2) : null;
  if (digits.startsWith('0')) digits = digits.substring(1);
  if (digits.isEmpty) return null;
  // Lebanese numbers have 7 (3 123 456) or 8 (70 123 456) digits after the leading 0.
  return digits.length <= 8 ? '961$digits' : digits;
}

/// A WhatsApp chat with [phone], with [text] ready to send; null when it holds no number.
String? whatsAppLink(String phone, {String? text}) {
  final number = whatsAppNumber(phone);
  return number == null ? null : 'https://wa.me/$number${text == null || text.isEmpty ? '' : '?text=${Uri.encodeComponent(text)}'}';
}
