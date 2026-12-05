using Core.Time;
using System.Globalization;
using Application.IServices.Sales;
using Core.Printing;

namespace Application.Services.Printing;

public record LowStockItem(string Name, string Category, decimal Stock, decimal Minimum);

/// <summary>A titled block of label / value rows (money already formatted by the caller).</summary>
public record ReportSection(string Title, IReadOnlyList<(string Label, string Value)> Rows);

public record StockValueItem(string Name, string Category, decimal Quantity, string UnitCost, string Value);

/// <summary>One product line of a purchase receipt; everything already formatted.</summary>
public record PurchaseReceiptLine(string Name, string Quantity, string UnitCost, string Total);

/// <summary>One returned line of a credit note; everything already formatted.</summary>
/// <param name="Quantity">The quantity with its unit when it is not pieces (<c>1.5 kg</c>).</param>
/// <param name="Mark">A VAT mark after the name (<c>exempt</c>, <c>zero-rated</c>), or null.</param>
public record CreditNoteLine(string Name, string Quantity, string Amount, string? Mark);

/// <summary>
/// Report pages as printable lines, so a report can go to the receipt printer or be saved as a
/// PDF from one definition. Receipt-paper reports are laid out as lists (a name line followed by
/// its figures) because 80mm paper has no room for table columns.
/// </summary>
public static class ReportDocuments
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private static string Money(decimal amount) => $"${amount.ToString("F2", Inv)}";

    private static string Signed(decimal amount) =>
        amount < 0 ? $"-${Math.Abs(amount).ToString("F2", Inv)}" : $"+${amount.ToString("F2", Inv)}";

    public static PrintDocument ZReport(ZReport report)
    {
        var lines = new List<PrintLine>
        {
            PrintLine.Header("Z-REPORT"),
            PrintLine.Centered("End of Day Summary"),
            PrintLine.Centered($"Session #{report.SessionId}"),
            PrintLine.Separator(),
            PrintLine.Bold("SESSION INFORMATION"),
            PrintLine.Row("Cashier:", report.CashierName),
            PrintLine.Row("Opened:", report.OpenedAt.UtcToLocal().ToString("yyyy-MM-dd HH:mm", Inv)),
            PrintLine.Row("Closed:", report.ClosedAt.UtcToLocal().ToString("yyyy-MM-dd HH:mm", Inv)),
            PrintLine.Row("Duration:", $"{(report.ClosedAt - report.OpenedAt).TotalHours.ToString("F1", Inv)} hours"),
            PrintLine.Separator(),
            PrintLine.Bold("SALES SUMMARY"),
            PrintLine.Row("Transactions:", report.TotalTransactions.ToString(Inv)),
            PrintLine.Row("Gross Sales:", Money(report.TotalSales)),
            PrintLine.Row("Discounts:", $"-{Money(report.TotalDiscounts)}"),
            PrintLine.Row("Adjustments:", Signed(report.TotalAdjustments)),
            PrintLine.Row("Net Sales:", Money(report.NetSales), bold: true),
            PrintLine.Separator(),
            PrintLine.Bold("PAYMENT METHODS"),
            PrintLine.Row("Cash:", Money(report.CashSales)),
            PrintLine.Row("Card:", Money(report.CardSales)),
            PrintLine.Row("Other:", Money(report.OtherPayments)),
            PrintLine.Separator(),
            PrintLine.Bold("CASH RECONCILIATION"),
            PrintLine.Row("Opening Cash:", Money(report.OpeningCash)),
            PrintLine.Row("Cash Sales:", $"+{Money(report.CashSales)}"),
            PrintLine.Row($"Cash Drops ({report.CashDropCount}):", $"-{Money(report.TotalCashDrops)}"),
            PrintLine.Row("Expected Cash:", Money(report.ExpectedCash), bold: true),
            PrintLine.Row("Actual Cash:", Money(report.ActualCash), bold: true),
            report.CashDifference == 0
                ? PrintLine.Centered("PERFECT BALANCE")
                : report.CashDifference > 0
                    ? PrintLine.Row("OVERAGE:", Signed(report.CashDifference), bold: true)
                    : PrintLine.Row("SHORTAGE:", Signed(report.CashDifference), bold: true),
        };

        if (report.CashDrops.Count > 0)
        {
            lines.Add(PrintLine.Separator());
            lines.Add(PrintLine.Bold("CASH DROPS"));
            foreach (var drop in report.CashDrops)
            {
                lines.Add(PrintLine.Row($"  {drop.DroppedAt.UtcToLocal().ToString("HH:mm", Inv)} {drop.Reason ?? "-"}", Money(drop.Amount)));
                if (!string.IsNullOrWhiteSpace(drop.Notes))
                    lines.Add(PrintLine.Plain($"    {drop.Notes}"));
            }
        }

        if (report.Orders.Count > 0)
        {
            lines.Add(PrintLine.Separator());
            lines.Add(PrintLine.Bold("TRANSACTIONS"));
            foreach (var order in report.Orders)
            {
                lines.Add(PrintLine.Row($"  {order.OrderNumber} {order.OrderDate.UtcToLocal().ToString("HH:mm", Inv)}", Money(order.TotalAmount)));
                var detail = string.Join(" - ", new[] { order.CustomerName, order.PaymentMethod }.Where(s => !string.IsNullOrWhiteSpace(s)));
                if (detail.Length > 0)
                    lines.Add(PrintLine.Plain($"    {detail}"));
            }
        }

        lines.Add(PrintLine.Spacer());
        lines.Add(PrintLine.Centered($"Generated {DateTime.Now.ToString("yyyy-MM-dd HH:mm", Inv)}"));
        lines.Add(PrintLine.Centered("Cash drawer reconciliation report"));

        return new PrintDocument($"Z-Report-Session-{report.SessionId}", lines);
    }

    public static PrintDocument LowStock(IReadOnlyCollection<LowStockItem> items)
    {
        var lines = new List<PrintLine>
        {
            PrintLine.Header("LOW STOCK"),
            PrintLine.Centered(DateTime.Now.ToString("yyyy-MM-dd HH:mm", Inv)),
            PrintLine.Row("Products:", items.Count.ToString(Inv)),
            PrintLine.Row("Out of stock:", items.Count(i => i.Stock <= 0).ToString(Inv)),
            PrintLine.Separator(),
        };

        foreach (var item in items)
        {
            lines.Add(PrintLine.Bold(item.Name));
            lines.Add(PrintLine.Row($"  {item.Category}", $"{item.Stock.ToString("0.###", Inv)} / min {item.Minimum.ToString("0.###", Inv)}"));
        }

        if (items.Count == 0)
            lines.Add(PrintLine.Centered("All products have enough stock"));

        return new PrintDocument("Low-Stock-Report", lines);
    }

    /// <summary>The sales report of a range of days: the totals, then one block per breakdown. The caller formats the figures.</summary>
    public static PrintDocument SalesReport(string from, string to, IReadOnlyList<(string Label, string Value)> totals, IReadOnlyList<ReportSection> sections)
    {
        var lines = new List<PrintLine>
        {
            PrintLine.Header("SALES REPORT"),
            PrintLine.Centered(from == to ? from : $"{from} - {to}"),
            PrintLine.Separator(),
        };
        lines.AddRange(totals.Select(t => PrintLine.Row(t.Label + ":", t.Value, bold: true)));

        foreach (var section in sections.Where(s => s.Rows.Count > 0))
        {
            lines.Add(PrintLine.Separator());
            lines.Add(PrintLine.Bold(section.Title));
            lines.AddRange(section.Rows.Select(r => PrintLine.Row(r.Label, r.Value)));
        }

        lines.Add(PrintLine.Spacer());
        lines.Add(PrintLine.Centered($"Generated {DateTime.Now.ToString("yyyy-MM-dd HH:mm", Inv)}"));
        return new PrintDocument($"Sales-Report-{from}-{to}", lines);
    }

    /// <summary>
    /// The paper that goes with a purchase: who it was bought from, what came in, what it cost and what is still owed.
    /// Quantities and money are formatted by the caller.
    /// </summary>
    public static PrintDocument PurchaseReceipt(
        string storeName,
        IReadOnlyList<string> storeLines,
        string number,
        string date,
        string supplier,
        string? supplierReference,
        string? enteredBy,
        IReadOnlyList<PurchaseReceiptLine> items,
        IReadOnlyList<(string Label, string Value)> totals,
        string? notes,
        string? cancelledNote)
    {
        var lines = new List<PrintLine> { PrintLine.Header(storeName.ToUpperInvariant()) };
        lines.AddRange(storeLines.Where(l => !string.IsNullOrWhiteSpace(l)).Select(PrintLine.Centered));
        lines.Add(PrintLine.Separator());
        lines.Add(PrintLine.Header("PURCHASE RECEIPT"));
        if (cancelledNote is not null)
            lines.Add(PrintLine.Header("*** CANCELLED ***"));
        lines.Add(PrintLine.Row("No:", number, bold: true));
        lines.Add(PrintLine.Row("Date:", date));
        lines.Add(PrintLine.Row("Supplier:", supplier));
        if (!string.IsNullOrWhiteSpace(supplierReference))
            lines.Add(PrintLine.Row("Supplier ref:", supplierReference));
        if (!string.IsNullOrWhiteSpace(enteredBy))
            lines.Add(PrintLine.Row("Received by:", enteredBy));
        lines.Add(PrintLine.Separator());

        foreach (var item in items)
        {
            lines.Add(PrintLine.Bold(item.Name));
            lines.Add(PrintLine.Row($"  {item.Quantity} x {item.UnitCost}", item.Total));
        }

        lines.Add(PrintLine.Separator());
        lines.AddRange(totals.Select((t, i) => PrintLine.Row(t.Label + ":", t.Value, bold: i == totals.Count - 1 || t.Label == "TOTAL")));

        if (!string.IsNullOrWhiteSpace(notes))
        {
            lines.Add(PrintLine.Separator());
            lines.Add(PrintLine.Bold("NOTES"));
            lines.Add(PrintLine.Plain(notes));
        }

        if (cancelledNote is not null)
        {
            lines.Add(PrintLine.Separator());
            lines.Add(PrintLine.Plain(cancelledNote));
        }

        lines.Add(PrintLine.Spacer());
        lines.Add(PrintLine.Plain("Received by: ______________________"));
        lines.Add(PrintLine.Spacer());
        lines.Add(PrintLine.Plain("Supplier:    ______________________"));
        lines.Add(PrintLine.Spacer());
        lines.Add(PrintLine.Centered($"Printed {DateTime.Now.ToString("yyyy-MM-dd HH:mm", Inv)}"));
        return new PrintDocument($"Purchase-{number}", lines);
    }

    /// <summary>
    /// A delivery note: what goes to the customer, with quantities but no prices, and lines to sign on receipt of the goods. Everything
    /// already formatted.
    /// </summary>
    /// <param name="items">Name and quantity (with its unit) of each line.</param>
    public static PrintDocument DeliveryNote(
        string storeName,
        IReadOnlyList<string> storeLines,
        string number,
        string date,
        IReadOnlyList<(string Label, string Value)> customer,
        IReadOnlyList<(string Name, string Quantity)> items,
        string? notes,
        string title = "DELIVERY NOTE",
        string filePrefix = "Delivery")
    {
        var lines = new List<PrintLine> { PrintLine.Header(storeName.ToUpperInvariant()) };
        lines.AddRange(storeLines.Where(l => !string.IsNullOrWhiteSpace(l)).Select(PrintLine.Centered));
        lines.Add(PrintLine.Separator());
        lines.Add(PrintLine.Header(title));
        lines.Add(PrintLine.Row("No:", number, bold: true));
        lines.Add(PrintLine.Row("Date:", date));
        lines.AddRange(customer.Where(c => !string.IsNullOrWhiteSpace(c.Value)).Select(c => PrintLine.Row($"{c.Label}:", c.Value)));
        lines.Add(PrintLine.Separator());
        lines.Add(PrintLine.Row("Item", "Qty", bold: true));
        foreach (var item in items)
            lines.Add(PrintLine.Row(item.Name, item.Quantity));
        lines.Add(PrintLine.Separator());
        lines.Add(PrintLine.Row("Lines:", items.Count.ToString(Inv), bold: true));

        if (!string.IsNullOrWhiteSpace(notes))
        {
            lines.Add(PrintLine.Separator());
            lines.Add(PrintLine.Bold("NOTES"));
            lines.Add(PrintLine.Plain(notes));
        }

        lines.Add(PrintLine.Spacer());
        lines.Add(PrintLine.Plain("Delivered by: ______________________"));
        lines.Add(PrintLine.Spacer());
        lines.Add(PrintLine.Plain("Received by:  ______________________"));
        lines.Add(PrintLine.Spacer());
        lines.Add(PrintLine.Plain("Signature:    ______________________"));
        lines.Add(PrintLine.Spacer());
        lines.Add(PrintLine.Centered($"Printed {DateTime.Now.ToString("yyyy-MM-dd HH:mm", Inv)}"));
        return new PrintDocument($"{filePrefix}-{number}", lines);
    }

    /// <summary>
    /// A credit note: what came back from a sale and the money given back, with the original receipt it reverses, the VAT given back
    /// (in LBP too) and a line for the customer to sign. Everything already formatted.
    /// </summary>
    /// <param name="sale">Label / value rows about the original sale and the customer; empty values are left out.</param>
    /// <param name="totals">Label / value rows; the last one (what was given back) is bold.</param>
    /// <param name="details">How the money went back and who made the return; empty values are left out.</param>
    /// <param name="reason">Why the items came back (free text, so a block of its own rather than a row).</param>
    public static PrintDocument CreditNote(
        string storeName,
        IReadOnlyList<string> storeLines,
        string? vatNumber,
        string number,
        string date,
        IReadOnlyList<(string Label, string Value)> sale,
        IReadOnlyList<CreditNoteLine> items,
        IReadOnlyList<(string Label, string Value)> totals,
        IReadOnlyList<(string Label, string Value)> details,
        string? reason)
    {
        var lines = new List<PrintLine> { PrintLine.Header(storeName.ToUpperInvariant()) };
        lines.AddRange(storeLines.Where(l => !string.IsNullOrWhiteSpace(l)).Select(PrintLine.Centered));
        if (!string.IsNullOrWhiteSpace(vatNumber))
            lines.Add(PrintLine.Centered($"VAT No. {vatNumber}"));
        lines.Add(PrintLine.Separator());
        lines.Add(PrintLine.Header("CREDIT NOTE"));
        lines.Add(PrintLine.Row("No:", number, bold: true));
        lines.Add(PrintLine.Row("Date:", date));
        lines.AddRange(sale.Where(r => !string.IsNullOrWhiteSpace(r.Value)).Select(r => PrintLine.Row($"{r.Label}:", r.Value)));
        lines.Add(PrintLine.Separator());

        lines.Add(PrintLine.Bold("RETURNED ITEMS"));
        foreach (var item in items)
        {
            lines.Add(PrintLine.Bold(item.Mark is null ? item.Name : $"{item.Name} ({item.Mark})"));
            lines.Add(PrintLine.Row($"  x {item.Quantity}", item.Amount));
        }

        lines.Add(PrintLine.Separator());
        lines.AddRange(totals.Select((t, i) => PrintLine.Row(t.Label + ":", t.Value, bold: i == totals.Count - 1)));

        var filled = details.Where(d => !string.IsNullOrWhiteSpace(d.Value)).ToList();
        if (filled.Count > 0)
        {
            lines.Add(PrintLine.Separator());
            lines.AddRange(filled.Select(d => PrintLine.Row($"{d.Label}:", d.Value)));
        }

        if (!string.IsNullOrWhiteSpace(reason))
        {
            lines.Add(PrintLine.Separator());
            lines.Add(PrintLine.Bold("REASON"));
            lines.Add(PrintLine.Plain(reason));
        }

        lines.Add(PrintLine.Spacer());
        lines.Add(PrintLine.Plain("Customer:  ______________________"));
        lines.Add(PrintLine.Spacer());
        lines.Add(PrintLine.Plain("Signature: ______________________"));
        lines.Add(PrintLine.Spacer());
        lines.Add(PrintLine.Centered($"Printed {DateTime.Now.ToString("yyyy-MM-dd HH:mm", Inv)}"));
        return new PrintDocument($"CreditNote-{number}", lines);
    }

    /// <summary>
    /// A proforma invoice: the prices of what the customer is about to buy, before any sale (no stock or money moves). Everything already
    /// formatted.
    /// </summary>
    /// <param name="items">Name, "quantity x unit price", line total.</param>
    /// <param name="totals">Label / value rows; the last one (the total) is bold.</param>
    public static PrintDocument Proforma(
        string storeName,
        IReadOnlyList<string> storeLines,
        string number,
        string date,
        string validUntil,
        IReadOnlyList<(string Label, string Value)> customer,
        IReadOnlyList<(string Name, string QuantityTimesPrice, string Total)> items,
        IReadOnlyList<(string Label, string Value)> totals,
        string? vatNote,
        string? notes)
    {
        var lines = new List<PrintLine> { PrintLine.Header(storeName.ToUpperInvariant()) };
        lines.AddRange(storeLines.Where(l => !string.IsNullOrWhiteSpace(l)).Select(PrintLine.Centered));
        lines.Add(PrintLine.Separator());
        lines.Add(PrintLine.Header("PROFORMA INVOICE"));
        lines.Add(PrintLine.Centered("Not a receipt - no payment received"));
        lines.Add(PrintLine.Row("No:", number, bold: true));
        lines.Add(PrintLine.Row("Date:", date));
        lines.Add(PrintLine.Row("Valid until:", validUntil));
        lines.AddRange(customer.Where(c => !string.IsNullOrWhiteSpace(c.Value)).Select(c => PrintLine.Row($"{c.Label}:", c.Value)));
        lines.Add(PrintLine.Separator());

        foreach (var item in items)
        {
            lines.Add(PrintLine.Bold(item.Name));
            lines.Add(PrintLine.Row($"  {item.QuantityTimesPrice}", item.Total));
        }

        lines.Add(PrintLine.Separator());
        lines.AddRange(totals.Select((t, i) => PrintLine.Row(t.Label + ":", t.Value, bold: i == totals.Count - 1)));
        if (!string.IsNullOrWhiteSpace(vatNote))
            lines.Add(PrintLine.Centered(vatNote));

        if (!string.IsNullOrWhiteSpace(notes))
        {
            lines.Add(PrintLine.Separator());
            lines.Add(PrintLine.Bold("NOTES"));
            lines.Add(PrintLine.Plain(notes));
        }

        lines.Add(PrintLine.Spacer());
        lines.Add(PrintLine.Centered("Prices may change after the date above."));
        lines.Add(PrintLine.Centered($"Printed {DateTime.Now.ToString("yyyy-MM-dd HH:mm", Inv)}"));
        return new PrintDocument($"Proforma-{number}", lines);
    }

    /// <summary>
    /// A statement of account on receipt paper (and the same lines as a PDF): opening balance, each movement as a list item (date and
    /// what it was, then the amount and the balance after it), the period's totals and the closing balance. Everything already formatted.
    /// </summary>
    /// <param name="party">"Customer" or "Supplier".</param>
    /// <param name="entries">Date, description, signed amount, balance after.</param>
    /// <param name="totals">Label / value rows under the entries; the last one is the closing balance (bold).</param>
    public static PrintDocument AccountStatement(
        string storeName,
        IReadOnlyList<string> storeLines,
        string party,
        string name,
        IReadOnlyList<(string Label, string Value)> details,
        string period,
        string opening,
        IReadOnlyList<(string Date, string Description, string Amount, string Balance)> entries,
        IReadOnlyList<(string Label, string Value)> totals,
        string? balanceNote,
        string fileName)
    {
        var lines = new List<PrintLine> { PrintLine.Header(storeName.ToUpperInvariant()) };
        lines.AddRange(storeLines.Where(l => !string.IsNullOrWhiteSpace(l)).Select(PrintLine.Centered));
        lines.Add(PrintLine.Separator());
        lines.Add(PrintLine.Header("STATEMENT OF ACCOUNT"));
        lines.Add(PrintLine.Row($"{party}:", name, bold: true));
        lines.AddRange(details.Where(d => !string.IsNullOrWhiteSpace(d.Value)).Select(d => PrintLine.Row($"{d.Label}:", d.Value)));
        lines.Add(PrintLine.Row("Period:", period));
        lines.Add(PrintLine.Separator());
        lines.Add(PrintLine.Row("Opening balance:", opening, bold: true));
        lines.Add(PrintLine.Separator());

        if (entries.Count == 0)
            lines.Add(PrintLine.Centered("No movements in this period"));
        foreach (var entry in entries)
        {
            lines.Add(PrintLine.Bold($"{entry.Date}  {entry.Description}"));
            lines.Add(PrintLine.Row($"  {entry.Amount}", $"Bal {entry.Balance}"));
        }

        lines.Add(PrintLine.Separator());
        lines.AddRange(totals.Select((t, i) => PrintLine.Row(t.Label + ":", t.Value, bold: i == totals.Count - 1)));
        if (!string.IsNullOrWhiteSpace(balanceNote))
            lines.Add(PrintLine.Centered(balanceNote));

        lines.Add(PrintLine.Spacer());
        lines.Add(PrintLine.Centered($"Printed {DateTime.Now.ToString("yyyy-MM-dd HH:mm", Inv)}"));
        return new PrintDocument(fileName, lines);
    }

    public static PrintDocument StockValue(IReadOnlyCollection<StockValueItem> items, string totalValue)
    {
        var lines = new List<PrintLine>
        {
            PrintLine.Header("STOCK VALUE"),
            PrintLine.Centered(DateTime.Now.ToString("yyyy-MM-dd HH:mm", Inv)),
            PrintLine.Row("Products:", items.Count.ToString(Inv)),
            PrintLine.Row("Total value:", totalValue, bold: true),
            PrintLine.Separator(),
        };

        foreach (var item in items)
        {
            lines.Add(PrintLine.Bold(item.Name));
            lines.Add(PrintLine.Row($"  {item.Quantity.ToString("0.###", Inv)} x {item.UnitCost}", item.Value));
        }

        return new PrintDocument("Stock-Value-Report", lines);
    }
}
