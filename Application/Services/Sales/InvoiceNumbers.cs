using System.Data.Common;
using System.Globalization;
using Core.Time;
using Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Application.Services.Sales;

/// <summary>Gives a sale its number in the yearly tax-invoice series.</summary>
public interface IInvoiceNumbers
{
    /// <summary>
    /// The sale's invoice number: the one it already has, or the next of its year's series (INV-2026-000001, INV-2026-000002...), saved on the
    /// receipt so the same invoice always carries the same number. Lebanese invoices must be numbered in one unbroken series; the daily receipt
    /// numbers restart each day, so the invoice has its own.
    /// </summary>
    Task<string> IssueAsync(int receiptId);
}

public sealed class InvoiceNumbers(ErpDbContext db) : IInvoiceNumbers
{
    /// <summary>INV-2026-000001; a further branch of a company puts its code in front (B2-INV-2026-000001), so branches never share a number.</summary>
    public static string Format(int year, int sequence, string? branchCode = null)
        => $"{BranchCode.Prefix(branchCode)}INV-{year.ToString(CultureInfo.InvariantCulture)}-{sequence.ToString("D6", CultureInfo.InvariantCulture)}";

    public async Task<string> IssueAsync(int receiptId)
    {
        for (var attempt = 0; ; attempt++)
        {
            var sale = await db.Receipts.IgnoreQueryFilters().AsNoTracking()
                .Where(r => r.Id == receiptId)
                .Select(r => new { r.InvoiceNumber, r.ReceiptDate })
                .FirstAsync();
            if (sale.InvoiceNumber is not null) return sale.InvoiceNumber;

            var year = sale.ReceiptDate.UtcToLocal().Year;
            var sequence = (await db.Receipts.IgnoreQueryFilters().Where(r => r.InvoiceYear == year).MaxAsync(r => r.InvoiceSequence) ?? 0) + 1;
            var number = Format(year, sequence, await BranchCode.ReadAsync(db));
            try
            {
                // Only a sale without a number takes one; another request that got there first wins, and its number is read again above.
                await db.Receipts.IgnoreQueryFilters()
                    .Where(r => r.Id == receiptId && r.InvoiceNumber == null)
                    .ExecuteUpdateAsync(set => set
                        .SetProperty(r => r.InvoiceNumber, number)
                        .SetProperty(r => r.InvoiceYear, year)
                        .SetProperty(r => r.InvoiceSequence, sequence)
                        .SetProperty(r => r.InvoicedAt, DateTime.UtcNow));
            }
            catch (DbException) when (attempt < 5)
            {
                // The same place was taken by another sale's invoice at the same moment: take the next one.
            }
        }
    }
}
