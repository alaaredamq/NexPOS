namespace Core.Printing;

/// <summary>
/// The Arabic of the fixed words on documents the law may ask for in Arabic (credit notes, receipt and payment vouchers), so each label
/// prints as "Date / التاريخ". Words it does not know print in English only.
/// </summary>
public static class Bilingual
{
    private static readonly Dictionary<string, string> Arabic = new(StringComparer.OrdinalIgnoreCase)
    {
        ["CREDIT NOTE"] = "إشعار دائن",
        ["RECEIPT VOUCHER"] = "سند قبض",
        ["PAYMENT VOUCHER"] = "سند صرف",
        ["No"] = "الرقم",
        ["Date"] = "التاريخ",
        ["Receipt"] = "الإيصال",
        ["Invoice"] = "الفاتورة",
        ["Sale date"] = "تاريخ البيع",
        ["Customer"] = "الزبون",
        ["Phone"] = "الهاتف",
        ["Received from"] = "استلمنا من",
        ["Paid to"] = "دفعنا إلى",
        ["AMOUNT RECEIVED"] = "المبلغ المقبوض",
        ["AMOUNT PAID"] = "المبلغ المدفوع",
        ["Counted as"] = "يحتسب",
        ["Rate"] = "سعر الصرف",
        ["In LBP"] = "بالليرة اللبنانية",
        ["Paid by"] = "طريقة الدفع",
        ["Reference"] = "المرجع",
        ["Note"] = "ملاحظة",
        ["Recorded by"] = "سجله",
        ["Received by"] = "المستلم",
        ["Received by (supplier)"] = "المستلم (المورد)",
        ["RETURNED ITEMS"] = "الأصناف المرتجعة",
        ["Excl. VAT"] = "قبل الضريبة",
        ["VAT"] = "الضريبة على القيمة المضافة",
        ["VAT in LBP"] = "الضريبة بالليرة اللبنانية",
        ["Total in LBP"] = "المجموع بالليرة اللبنانية",
        ["TOTAL GIVEN BACK"] = "المبلغ المردود",
        ["Given back by"] = "طريقة الرد",
        ["Made by"] = "أعده",
        ["REASON"] = "السبب",
        ["CANCELLED"] = "ملغى",
        ["Signature"] = "التوقيع",
        ["VAT No."] = "الرقم الضريبي",
    };

    /// <summary>The Arabic of <paramref name="english"/>, or null. "VAT 11%" is found as "VAT".</summary>
    public static string? ArabicOf(string english)
    {
        if (Arabic.TryGetValue(english.Trim(), out var arabic)) return arabic;
        return english.StartsWith("VAT ", StringComparison.OrdinalIgnoreCase) && english.EndsWith('%') ? Arabic["VAT"] : null;
    }

    /// <summary>"Date / التاريخ", or the English alone when there is no Arabic for it.</summary>
    public static string Label(string english) => ArabicOf(english) is { } arabic ? $"{english} / {arabic}" : english;
}
