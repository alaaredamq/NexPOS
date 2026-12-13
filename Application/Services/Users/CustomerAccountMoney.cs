using Application.Services.Products;
using Core.Entities.Sales;
using Core.Enum;
using Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Application.Services.Users;

/// <summary>
/// What a sale is worth on a customer's account. Accounts are kept in the shop's default currency whatever currency the sale was made in;
/// the receipt and its payments stay in the sale's currency.
/// </summary>
public static class CustomerAccountMoney
{
    private const int MoneyDecimals = 2;

    /// <summary>
    /// <paramref name="amount"/> of a sale in <paramref name="currencyId"/>, in the currency of the accounts at today's rate (the same one the
    /// cart was priced with). A real debt is worth at least a cent, so a sale on account always has its ledger entry.
    /// </summary>
    public static async Task<decimal> FromSaleAsync(ErpDbContext db, decimal amount, int currencyId)
    {
        var worth = await ConvertAsync(db, amount, currencyId);
        return amount > 0 && worth <= 0 ? 0.01m : worth;
    }

    /// <summary>
    /// What a return refunded to the account takes off it. The part the sale put on the account comes off first, at the sale's own rate (what
    /// its ledger entry added for its amount), so returning it all, in any number of steps, takes off exactly what was added even if the rate
    /// changed since. What the customer really paid is credited at today's rate, as a cash refund is.
    /// </summary>
    /// <param name="refund">The return's total, in the receipt's currency.</param>
    /// <param name="refundedBefore">What earlier returns of this receipt already refunded to the account, in the receipt's currency.</param>
    public static async Task<decimal> OfReturnAsync(ErpDbContext db, Receipt receipt, decimal refund, decimal refundedBefore)
    {
        if (receipt.CurrencyId == (await DefaultCurrencyAsync(db)).Id) return refund;

        // Whoever the sale was moved to since, its Sale entry says what it was counted for (also when that customer was deleted).
        var added = await db.CustomerDebtTransactions.IgnoreQueryFilters().AsNoTracking()
            .Where(t => t.OrderId == receipt.OrderId && t.Type == CustomerDebtTransactionType.Sale)
            .OrderBy(t => t.Id).Select(t => (decimal?)t.Amount).FirstOrDefaultAsync();
        if (added is null) return await ConvertAsync(db, refund, receipt.CurrencyId);

        // The receipt's own method is the account: its payment line is the part that was not paid (the whole total on receipts without lines).
        var lines = await db.ReceiptPayments.AsNoTracking()
            .Where(p => p.ReceiptId == receipt.Id && p.PaymentMethodId == receipt.PaymentMethodId && !p.IsDeleted)
            .Select(p => p.Amount).ToListAsync();
        var onAccount = lines.Count > 0 ? lines.Sum() : receipt.TotalAmount;
        if (onAccount <= 0) return await ConvertAsync(db, refund, receipt.CurrencyId);

        decimal TakenOffAfter(decimal refunded) => Round(Math.Min(refunded, onAccount) * added.Value / onAccount);
        var paidPart = Math.Max(0, refundedBefore + refund - onAccount) - Math.Max(0, refundedBefore - onAccount);
        return TakenOffAfter(refundedBefore + refund) - TakenOffAfter(refundedBefore) + await ConvertAsync(db, paidPart, receipt.CurrencyId);
    }

    private static async Task<decimal> ConvertAsync(ErpDbContext db, decimal amount, int currencyId)
    {
        var account = await DefaultCurrencyAsync(db);
        if (currencyId == account.Id || amount == 0) return amount;
        var from = await db.Currencies.AsNoTracking().FirstAsync(c => c.Id == currencyId);
        return Round(PriceRules.ConvertViaUsd(amount, from, account));
    }

    private static async Task<Currency> DefaultCurrencyAsync(ErpDbContext db)
        => await db.Currencies.AsNoTracking().OrderByDescending(c => c.IsDefault).ThenBy(c => c.Id).FirstAsync();

    private static decimal Round(decimal value) => Math.Round(value, MoneyDecimals, MidpointRounding.AwayFromZero);
}
