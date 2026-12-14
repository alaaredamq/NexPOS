using Application.IServices.Base;
using Application.IServices.Finance;
using Application.Services.Sales;
using Application.Services.Vat;
using Core.Auditing;
using Core.Entities.Finance;
using Core.Entities.Products;
using Core.Entities.Sales;
using Core.Entities.Users;
using Core.Enum;
using Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Application.Services.Finance;

public sealed class VoucherService(ErpDbContext db, ICurrencyConversionService conversion, IAuditTrail audit) : IVoucherService
{
    private const int MoneyDecimals = 2;

    // ---- record -----------------------------------------------------------------------------------------------

    public async Task<MoneyVoucher> CollectAsync(int customerId, NewVoucher request, int userId)
    {
        var (amount, currency) = await CheckAsync(request);
        var customer = await db.Customers.AsNoTracking().FirstOrDefaultAsync(c => c.Id == customerId)
            ?? throw new VoucherRuleException(VoucherRuleException.AccountNotFound, "That customer no longer exists.");

        var money = await MoneyAsync();
        var accountAmount = money.ToMain(amount, currency.Id);
        if (accountAmount <= 0)
            throw new VoucherRuleException(VoucherRuleException.BadAmount, "The amount is too small.");

        var voucher = await SaveAsync(VoucherKind.Receipt, request, amount, currency, accountAmount, userId, walletId: null, occurredAtUtc: null,
            customerId: customer.Id, supplierId: null,
            ledger: number =>
            {
                var entry = new CustomerDebtTransaction(customer.Id, userId, -accountAmount, CustomerDebtTransactionType.Payment,
                    LedgerNote(number, request.Method, request.Reference, request.Notes))
                {
                    CurrencyId = currency.Id == money.MainId ? null : currency.Id,
                    CurrencyAmount = currency.Id == money.MainId ? null : -amount,
                };
                db.CustomerDebtTransactions.Add(entry);
                return entry;
            },
            balance: async () => (await db.Customers.FirstAsync(c => c.Id == customer.Id)).Balance -= accountAmount);

        audit.LogBusiness(AuditActions.VoucherRecorded,
            $"Receipt voucher {voucher.Number}: {amount:0.##} {currency.Code} by {request.Method} from '{customer.FirstName} {customer.LastName}'",
            nameof(MoneyVoucher), entityId: voucher.Id, entityLabel: voucher.Number,
            details: new { voucher.Id, customerId, amount, currency = currency.Code, accountAmount, method = request.Method.ToString(), voucher.CashDropId, voucher.WalletTransactionId });
        return (await GetAsync(voucher.Id))!;
    }

    public async Task<MoneyVoucher> PaySupplierAsync(int supplierId, NewVoucher request, int userId, int? walletId = null, DateTime? occurredAtUtc = null)
    {
        var (amount, currency) = await CheckAsync(request);
        var supplier = await db.Suppliers.AsNoTracking().FirstOrDefaultAsync(s => s.Id == supplierId && !s.IsDeleted)
            ?? throw new VoucherRuleException(VoucherRuleException.AccountNotFound, "That supplier no longer exists.");

        // The supplier's balance is in their own currency, converted the way their purchases are.
        var accountAmount = currency.Id == supplier.CurrencyId
            ? amount
            : Math.Round(await conversion.ConvertAmountAsync(amount, currency.Id, supplier.CurrencyId, supplier.Id), MoneyDecimals);
        if (accountAmount <= 0)
            throw new VoucherRuleException(VoucherRuleException.BadAmount, "The amount is too small.");

        var voucher = await SaveAsync(VoucherKind.Payment, request, amount, currency, accountAmount, userId, walletId, occurredAtUtc,
            customerId: null, supplierId: supplier.Id,
            ledger: number =>
            {
                var entry = new SupplierDebtTransaction(supplier.Id, userId, -accountAmount, SupplierDebtTransactionType.Payment,
                    LedgerNote(number, request.Method, request.Reference, request.Notes))
                {
                    CurrencyId = currency.Id == supplier.CurrencyId ? null : currency.Id,
                    CurrencyAmount = currency.Id == supplier.CurrencyId ? null : -amount,
                };
                db.SupplierDebtTransactions.Add(entry);
                return entry;
            },
            balance: async () => (await db.Suppliers.FirstAsync(s => s.Id == supplier.Id)).Balance -= accountAmount);

        audit.LogBusiness(AuditActions.VoucherRecorded,
            $"Payment voucher {voucher.Number}: {amount:0.##} {currency.Code} by {request.Method} to '{supplier.Name}'",
            nameof(MoneyVoucher), entityId: voucher.Id, entityLabel: voucher.Number,
            details: new { voucher.Id, supplierId, amount, currency = currency.Code, accountAmount, method = request.Method.ToString(), voucher.CashDropId, voucher.WalletTransactionId });
        return (await GetAsync(voucher.Id))!;
    }

    /// <summary>
    /// The one transaction behind both kinds: the money first (so a drawer that is not open or a missing wallet saves nothing), then
    /// the ledger row and the balance, then the voucher with the next number of its kind.
    /// </summary>
    private async Task<MoneyVoucher> SaveAsync(VoucherKind kind, NewVoucher request, decimal amount, Currency currency, decimal accountAmount, int userId,
        int? walletId, DateTime? occurredAtUtc, int? customerId, int? supplierId,
        Func<string, object> ledger, Func<Task> balance)
    {
        var moneyIn = kind == VoucherKind.Receipt;
        CashDrawerSession? drawer = null;
        Wallet? wallet = null;
        if (request.Method == VoucherMethod.Cash)
        {
            drawer = await OpenDrawerAsync(userId)
                ?? throw new VoucherRuleException(VoucherRuleException.DrawerNotOpen,
                    moneyIn ? "Open your cash drawer first to take the cash into it." : "Open your cash drawer first to pay from it.");
        }
        else if (request.Method == VoucherMethod.Whish)
        {
            wallet = await db.Wallets.AsNoTracking()
                .Where(w => w.Provider == WalletProvider.Whish && w.IsActive && !w.IsDeleted && (walletId == null || w.Id == walletId))
                .OrderBy(w => w.Id).FirstOrDefaultAsync()
                ?? throw new VoucherRuleException(VoucherRuleException.NoWhishWallet, "Set up the shop's Whish wallet first.");
        }

        var lbpRate = await VatLbp.RateAsync(db, currency.Id);
        MoneyVoucher? voucher = null;
        var strategy = db.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync();
            var sequence = (await db.MoneyVouchers.Where(v => v.Kind == kind).MaxAsync(v => (int?)v.Sequence) ?? 0) + 1;
            var number = MoneyVoucher.FormatNumber(kind, sequence);
            var who = await AccountNameAsync(customerId, supplierId);

            voucher = new MoneyVoucher
            {
                Kind = kind,
                Sequence = sequence,
                VoucherDate = occurredAtUtc ?? DateTime.UtcNow,
                CustomerId = customerId,
                SupplierId = supplierId,
                Amount = amount,
                CurrencyId = currency.Id,
                AccountAmount = accountAmount,
                LbpRate = lbpRate,
                Method = request.Method,
                Reference = Clean(request.Reference, 100),
                Notes = Clean(request.Notes, 500),
                UserId = userId,
            };

            if (drawer is not null)
            {
                // Money in is a negative drop: the drawer's expected cash goes up, in the notes it really came in.
                var inMain = (await MoneyAsync()).ToMain(amount, currency.Id);
                var drop = await new CashDrop(drawer.Id, userId, moneyIn ? -inMain : inMain, moneyIn ? $"Debt payment {number}" : $"Supplier payment {number}", who)
                    .TakenInAsync(db, currency.Id, moneyIn ? -amount : amount);
                db.Set<CashDrop>().Add(drop);
                await db.SaveChangesAsync();
                voucher.CashDropId = drop.Id;
            }
            else if (wallet is not null)
            {
                var row = new WalletTransaction(wallet.Id, moneyIn ? WalletTransactionType.CustomerPayment : WalletTransactionType.SupplierPayment,
                    moneyIn ? amount : -amount, currency.Id, userId, voucher.Reference, $"{number} {who}".Trim())
                {
                    SupplierId = supplierId,
                };
                if (occurredAtUtc is { } at) row.OccurredAt = at;
                db.WalletTransactions.Add(row);
                await db.SaveChangesAsync();
                voucher.WalletTransactionId = row.Id;
            }

            var entry = ledger(number);
            await balance();
            await db.SaveChangesAsync();
            voucher.LedgerEntryId = entry switch { CustomerDebtTransaction c => c.Id, SupplierDebtTransaction s => s.Id, _ => 0 };

            db.MoneyVouchers.Add(voucher);
            await db.SaveChangesAsync();
            switch (entry)
            {
                case CustomerDebtTransaction c: c.VoucherId = voucher.Id; break;
                case SupplierDebtTransaction s: s.VoucherId = voucher.Id; break;
            }
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
        });
        return voucher!;
    }

    // ---- cancel -----------------------------------------------------------------------------------------------

    public async Task<MoneyVoucher?> CancelAsync(int id, int userId, string? reason)
    {
        var voucher = await db.MoneyVouchers.FirstOrDefaultAsync(v => v.Id == id);
        if (voucher is null) return null;
        if (voucher.IsCancelled)
            throw new VoucherRuleException(VoucherRuleException.AlreadyCancelled, "This voucher is already cancelled.");
        var why = Clean(reason, 500)
            ?? throw new VoucherRuleException(VoucherRuleException.ReasonRequired, "Say why the voucher is cancelled.");

        // The cash goes back the way it came: off the drop while its drawer is still open, or as a drop the other way on today's drawer.
        CashDrop? original = voucher.CashDropId is { } dropId ? await db.Set<CashDrop>().Include(d => d.CashDrawerSession).FirstOrDefaultAsync(d => d.Id == dropId) : null;
        CashDrawerSession? today = null;
        if (original is { IsDeleted: false } && !original.CashDrawerSession.IsOpen)
        {
            today = await OpenDrawerAsync(userId)
                ?? throw new VoucherRuleException(VoucherRuleException.DrawerNotOpen,
                    "The drawer that took this cash is closed. Open your cash drawer first to put the money back through it.");
        }

        var number = voucher.Number;
        var strategy = db.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync();

            if (original is { IsDeleted: false })
            {
                if (today is null)
                {
                    original.IsDeleted = true;
                    original.UpdatedAt = DateTime.UtcNow;
                }
                else
                {
                    db.Set<CashDrop>().Add(new CashDrop(today.Id, userId, -original.Amount, $"Cancelled {number}", why)
                    {
                        CurrencyId = original.CurrencyId,
                        CurrencyAmount = -original.CurrencyAmount,
                    });
                }
            }

            if (voucher.WalletTransactionId is { } rowId && await db.WalletTransactions.AsNoTracking().FirstOrDefaultAsync(t => t.Id == rowId) is { } row)
            {
                db.WalletTransactions.Add(new WalletTransaction(row.WalletId, row.Type, -row.Amount, row.CurrencyId, userId, row.Reference, $"Cancelled {number}: {why}")
                {
                    SupplierId = row.SupplierId,
                    ReversesId = row.Id,
                });
            }

            if (voucher.CustomerId is { } customerId)
            {
                var paid = await db.CustomerDebtTransactions.AsNoTracking().FirstOrDefaultAsync(t => t.Id == voucher.LedgerEntryId);
                db.CustomerDebtTransactions.Add(new CustomerDebtTransaction(customerId, userId, voucher.AccountAmount, CustomerDebtTransactionType.PaymentCancelled,
                    $"{number} cancelled: {why}")
                {
                    CurrencyId = paid?.CurrencyId,
                    CurrencyAmount = -paid?.CurrencyAmount,
                    VoucherId = voucher.Id,
                });
                var customer = await db.Customers.IgnoreQueryFilters().FirstAsync(c => c.Id == customerId);
                customer.Balance += voucher.AccountAmount;
            }
            else if (voucher.SupplierId is { } supplierId)
            {
                var paid = await db.SupplierDebtTransactions.AsNoTracking().FirstOrDefaultAsync(t => t.Id == voucher.LedgerEntryId);
                db.SupplierDebtTransactions.Add(new SupplierDebtTransaction(supplierId, userId, voucher.AccountAmount, SupplierDebtTransactionType.PaymentCancelled,
                    $"{number} cancelled: {why}")
                {
                    CurrencyId = paid?.CurrencyId,
                    CurrencyAmount = -paid?.CurrencyAmount,
                    VoucherId = voucher.Id,
                });
                var supplier = await db.Suppliers.FirstAsync(s => s.Id == supplierId);
                supplier.Balance += voucher.AccountAmount;
            }

            voucher.IsCancelled = true;
            voucher.CancelledAt = DateTime.UtcNow;
            voucher.CancelledByUserId = userId;
            voucher.CancelReason = why;
            voucher.UpdatedAt = DateTime.UtcNow;
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
        });

        audit.LogBusiness(AuditActions.VoucherCancelled, $"Voucher {number} cancelled: {why}",
            nameof(MoneyVoucher), entityId: voucher.Id, entityLabel: number, details: new { voucher.Id, why });
        return await GetAsync(id);
    }

    // ---- reads ------------------------------------------------------------------------------------------------

    public async Task<MoneyVoucher?> GetAsync(int id)
        => await db.MoneyVouchers.AsNoTracking()
            .Include(v => v.Currency).Include(v => v.User)
            .Include(v => v.Customer).Include(v => v.Supplier)
            .FirstOrDefaultAsync(v => v.Id == id);

    public async Task<(List<MoneyVoucher> Rows, int Total)> SearchAsync(VoucherFilter filter, int skip, int take)
    {
        var query = db.MoneyVouchers.AsNoTracking().Include(v => v.Currency).Include(v => v.Customer).Include(v => v.Supplier).AsQueryable();
        if (filter.Kind is { } kind) query = query.Where(v => v.Kind == kind);
        if (filter.CustomerId is { } customerId) query = query.Where(v => v.CustomerId == customerId);
        if (filter.SupplierId is { } supplierId) query = query.Where(v => v.SupplierId == supplierId);
        if (filter.FromUtc is { } from) query = query.Where(v => v.VoucherDate >= from);
        if (filter.ToUtc is { } to) query = query.Where(v => v.VoucherDate <= to);
        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var q = filter.Search.Trim().ToLower();
            // "RV-12" or "pv-000012" finds that voucher.
            var dash = q.IndexOf('-');
            var sequence = dash == 2 && int.TryParse(q[3..], out var n) ? n : (int?)null;
            var prefixKind = q.StartsWith("rv") ? VoucherKind.Receipt : q.StartsWith("pv") ? VoucherKind.Payment : (VoucherKind?)null;
            query = query.Where(v => (v.Reference != null && v.Reference.ToLower().Contains(q)) || (v.Notes != null && v.Notes.ToLower().Contains(q))
                || (v.Customer != null && (v.Customer.FirstName + " " + v.Customer.LastName).ToLower().Contains(q))
                || (v.Supplier != null && v.Supplier.Name.ToLower().Contains(q))
                || (sequence != null && prefixKind != null && v.Kind == prefixKind && v.Sequence == sequence));
        }
        var total = await query.CountAsync();
        var rows = await query.OrderByDescending(v => v.VoucherDate).ThenByDescending(v => v.Id).Skip(skip).Take(take).ToListAsync();
        return (rows, total);
    }

    public async Task<decimal> AccountBalanceAsync(VoucherKind kind, int accountId) => kind == VoucherKind.Receipt
        ? await db.Customers.IgnoreQueryFilters().Where(c => c.Id == accountId).Select(c => c.Balance).FirstOrDefaultAsync()
        : await db.Suppliers.Where(s => s.Id == accountId).Select(s => s.Balance).FirstOrDefaultAsync();

    public async Task<Currency?> AccountCurrencyAsync(MoneyVoucher voucher)
    {
        if (voucher.Kind == VoucherKind.Payment && voucher.SupplierId is { } supplierId)
        {
            var currencyId = await db.Suppliers.AsNoTracking().Where(s => s.Id == supplierId).Select(s => (int?)s.CurrencyId).FirstOrDefaultAsync();
            if (currencyId is { } id) return await db.Currencies.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id);
        }
        return (await MoneyAsync()).Main;
    }

    // ---- helpers ----------------------------------------------------------------------------------------------

    private async Task<(decimal Amount, Currency Currency)> CheckAsync(NewVoucher request)
    {
        var amount = Math.Round(request.Amount, MoneyDecimals);
        if (amount <= 0)
            throw new VoucherRuleException(VoucherRuleException.BadAmount, "The amount must be above zero.");
        if (!Enum.IsDefined(request.Method))
            throw new VoucherRuleException(VoucherRuleException.BadAmount, "Pick how the money was paid.");
        var currency = await db.Currencies.AsNoTracking().FirstOrDefaultAsync(c => c.Id == request.CurrencyId)
            ?? throw new VoucherRuleException(VoucherRuleException.UnknownCurrency, "Pick the currency of the money.");
        return (amount, currency);
    }

    private async Task<DrawerMoney> MoneyAsync() => new(await db.Currencies.AsNoTracking().ToListAsync());

    private Task<CashDrawerSession?> OpenDrawerAsync(int userId)
        => db.Set<CashDrawerSession>().AsNoTracking().FirstOrDefaultAsync(s => s.UserId == userId && s.IsOpen && !s.IsDeleted);

    private async Task<string> AccountNameAsync(int? customerId, int? supplierId)
    {
        if (customerId is { } c)
            return await db.Customers.AsNoTracking().Where(x => x.Id == c).Select(x => (x.FirstName + " " + x.LastName).Trim()).FirstOrDefaultAsync() ?? "";
        if (supplierId is { } s)
            return await db.Suppliers.AsNoTracking().Where(x => x.Id == s).Select(x => x.Name).FirstOrDefaultAsync() ?? "";
        return "";
    }

    private static string LedgerNote(string number, VoucherMethod method, string? reference, string? notes)
    {
        var text = $"{number} ({MethodName(method)}{(string.IsNullOrWhiteSpace(reference) ? "" : $" {reference.Trim()}")})";
        return string.IsNullOrWhiteSpace(notes) ? text : $"{text}: {notes.Trim()}";
    }

    public static string MethodName(VoucherMethod method) => method switch
    {
        VoucherMethod.Cash => "cash",
        VoucherMethod.Whish => "Whish",
        VoucherMethod.Card => "card",
        VoucherMethod.Bank => "bank transfer",
        VoucherMethod.Cheque => "cheque",
        _ => "other",
    };

    private static string? Clean(string? text, int max)
    {
        var t = text?.Trim();
        return string.IsNullOrEmpty(t) ? null : t.Length > max ? t[..max] : t;
    }
}
