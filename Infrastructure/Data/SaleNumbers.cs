using System.Globalization;
using Core.Entities.Sales;
using Microsoft.EntityFrameworkCore;

namespace Infrastructure.Data;

/// <summary>
/// A sale's number: the branch's two-digit number, then that branch's own six-digit serial (<c>01-002362</c> at the first branch,
/// <c>02-038093</c> at the second). The serial never restarts, so a number is never issued twice by one branch, and the branch part keeps two
/// branches of one company apart. The order and its receipt carry the same number: the receipt takes the next serial when the sale is
/// made, and the order is shown with its receipt's number everywhere.
/// <para>
/// Sales made before this numbering keep the numbers they were printed with (<c>RCP-20261215-002</c>); their orders show that number too.
/// An order with no receipt (one whose receipt failed) is shown by its id, <c>ORD-000042</c>, as before.
/// </para>
/// </summary>
public static class SaleNumbers
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>The branch's number from its code (B2 is 2); 1 for the first branch, which has no code.</summary>
    public static int BranchNumber(string? branchCode)
        => BranchCode.Clean(branchCode) is { } code && int.TryParse(code.AsSpan(1), NumberStyles.None, Inv, out var n) && n > 0 ? n : 1;

    /// <summary>What every number of this branch starts with: <c>"01-"</c>, <c>"02-"</c>...</summary>
    public static string Prefix(string? branchCode) => BranchNumber(branchCode).ToString("D2", Inv) + "-";

    /// <summary><c>01-000001</c>. Past 999,999 the serial simply grows a digit.</summary>
    public static string Format(string? branchCode, long serial) => Prefix(branchCode) + serial.ToString("D6", Inv);

    /// <summary>The serial of a number of this shape, or null for anything else (an older number, another branch's prefix).</summary>
    public static long? SerialOf(string number, string prefix)
        => number.StartsWith(prefix, StringComparison.Ordinal) && number.Length >= prefix.Length + 6
           && long.TryParse(number.AsSpan(prefix.Length), NumberStyles.None, Inv, out var serial) ? serial : null;

    /// <summary>An order that has no receipt.</summary>
    public static string OfOrderWithoutReceipt(int orderId) => $"ORD-{orderId.ToString("D6", Inv)}";

    /// <summary>
    /// The next number for this shop PC's branch: one more than the highest serial already issued with its prefix, deleted and void
    /// receipts included (the unique index on the number covers them). The numbers are fixed width, so the longest and then the highest
    /// is the last one; nothing is loaded but that one.
    /// </summary>
    public static async Task<string> NextAsync(ErpDbContext db)
    {
        var code = await BranchCode.ReadAsync(db);
        var prefix = Prefix(code);
        var candidates = await db.Set<Receipt>().IgnoreQueryFilters().AsNoTracking()
            .Where(r => r.ReceiptNumber.StartsWith(prefix))
            .OrderByDescending(r => r.ReceiptNumber.Length).ThenByDescending(r => r.ReceiptNumber)
            .Select(r => r.ReceiptNumber)
            .Take(20)
            .ToListAsync();
        var highest = candidates.Select(n => SerialOf(n, prefix) ?? 0).DefaultIfEmpty(0).Max();
        return Format(code, highest + 1);
    }

    /// <summary>The number of each order: its receipt's number (the first one, if it was ever given more), else <c>ORD-000042</c>.</summary>
    public static async Task<Dictionary<int, string>> OfOrdersAsync(ErpDbContext db, IEnumerable<int> orderIds)
    {
        var ids = orderIds.Distinct().ToList();
        var found = new Dictionary<int, string>();
        // In slices, so a long Z report never builds one enormous IN list.
        foreach (var slice in ids.Chunk(500))
        {
            var rows = await db.Set<Receipt>().IgnoreQueryFilters().AsNoTracking()
                .Where(r => slice.Contains(r.OrderId))
                .Select(r => new { r.OrderId, r.Id, r.ReceiptNumber })
                .ToListAsync();
            foreach (var g in rows.GroupBy(r => r.OrderId))
                found[g.Key] = g.OrderBy(r => r.Id).First().ReceiptNumber;
        }
        return ids.ToDictionary(id => id, id => found.TryGetValue(id, out var number) ? number : OfOrderWithoutReceipt(id));
    }

    public static async Task<string> OfOrderAsync(ErpDbContext db, int orderId) => (await OfOrdersAsync(db, [orderId]))[orderId];
}
