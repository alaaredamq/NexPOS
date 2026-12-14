using Application.IServices.Sales;
using Application.Services.Sales;
using Core.Entities.Sales;
using Core.Time;
using Web.Api.Infrastructure;
using Web.Api.Wallets.Contracts;

namespace Web.Api.Wallets;

/// <summary>The "Whish Wallet" page: the wallet, its balance per currency, its movements, and ticking them off.</summary>
public interface IWalletApiService
{
    Task<IReadOnlyList<WalletDto>> GetAllAsync();

    /// <summary>Null when there is no such wallet.</summary>
    Task<WalletDto?> GetAsync(int id);

    /// <summary>Throws <see cref="InvalidOperationException"/> when the shop already has a Whish wallet.</summary>
    Task<WalletDto> CreateWhishAsync(CreateWalletRequest request, int userId);

    Task<WalletDto?> UpdateAsync(int id, UpdateWalletRequest request);

    Task<PagedResult<WalletTransactionDto>> GetTransactionsAsync(int walletId, WalletTransactionQuery filter, PagedQuery paging);

    /// <summary>
    /// Records money moved by hand. Throws <see cref="KeyNotFoundException"/> for an unknown wallet and <see cref="ArgumentException"/>
    /// (with the field as its parameter name) for a refused value.
    /// </summary>
    Task<WalletTransactionDto> AddMovementAsync(int walletId, WalletMovementRequest request, int userId);

    Task<int> SetCheckedAsync(int walletId, WalletCheckRequest request, int userId);

    /// <summary>Saves the online payment keys. Throws <see cref="ArgumentException"/> (field as parameter name) for a refused value.</summary>
    Task<WalletDto?> SetOnlineAsync(int walletId, WalletOnlineRequest request);
}

/// <summary>The filters of the movements list. Dates are local days and include both ends.</summary>
public sealed class WalletTransactionQuery
{
    public DateOnly? From { get; init; }

    public DateOnly? To { get; init; }

    public string? Type { get; init; }

    /// <summary><c>checked</c>, <c>unchecked</c> or empty for both.</summary>
    public string? Status { get; init; }

    public int? CurrencyId { get; init; }
}

public sealed class WalletApiService : IWalletApiService
{
    /// <summary>The types a person may record; Sale and SaleReversal come from checkout and the void only.</summary>
    private static readonly WalletTransactionType[] ManualTypes =
    [
        WalletTransactionType.Deposit, WalletTransactionType.Withdrawal, WalletTransactionType.SupplierPayment,
        WalletTransactionType.Fee, WalletTransactionType.Adjustment,
    ];

    private readonly IWalletService _wallets;
    private readonly IWalletPaymentService _payments;
    private readonly Application.IServices.Licensing.ILicenseService _license;
    private readonly Application.IServices.Finance.IVoucherService? _vouchers;

    public WalletApiService(IWalletService wallets, IWalletPaymentService payments, Application.IServices.Licensing.ILicenseService license,
        Application.IServices.Finance.IVoucherService? vouchers = null)
    {
        _wallets = wallets;
        _payments = payments;
        _license = license;
        _vouchers = vouchers;
    }

    public async Task<WalletDto?> SetOnlineAsync(int walletId, WalletOnlineRequest request)
    {
        if (!Enum.TryParse<WalletOnlineMode>(request.Mode, ignoreCase: true, out var mode) || !Enum.IsDefined(mode))
            throw new ArgumentException("Pick Off, Test or Live.", "mode");

        var current = await _wallets.GetAsync(walletId);
        if (current is null) return null;
        if (mode != WalletOnlineMode.Off)
        {
            if (string.IsNullOrWhiteSpace(request.Channel)) throw new ArgumentException("Type the channel Whish gave you.", "channel");
            if (string.IsNullOrWhiteSpace(request.Secret) && string.IsNullOrWhiteSpace(current.ApiSecret))
                throw new ArgumentException("Type the secret Whish gave you.", "secret");
            if (string.IsNullOrWhiteSpace(request.WebsiteUrl)) throw new ArgumentException("Type the website Whish registered for you.", "websiteUrl");
        }

        var saved = await _payments.SetOnlineAsync(walletId, mode, request.Channel, request.Secret, request.WebsiteUrl);
        return saved is null ? null : await ToDtoAsync(saved);
    }

    public async Task<IReadOnlyList<WalletDto>> GetAllAsync()
    {
        var list = new List<WalletDto>();
        foreach (var wallet in await _wallets.GetAllAsync())
            list.Add(await ToDtoAsync(wallet));
        return list;
    }

    public async Task<WalletDto?> GetAsync(int id) =>
        await _wallets.GetAsync(id) is { } wallet ? await ToDtoAsync(wallet) : null;

    public async Task<WalletDto> CreateWhishAsync(CreateWalletRequest request, int userId)
    {
        var name = string.IsNullOrWhiteSpace(request.Name) ? "Whish" : request.Name;
        var wallet = await _wallets.CreateWhishAsync(name, request.AccountNumber, userId);
        return await ToDtoAsync(wallet);
    }

    public async Task<WalletDto?> UpdateAsync(int id, UpdateWalletRequest request) =>
        await _wallets.UpdateAsync(id, request.Name, request.AccountNumber, request.IsActive) is { } wallet ? await ToDtoAsync(wallet) : null;

    public async Task<PagedResult<WalletTransactionDto>> GetTransactionsAsync(int walletId, WalletTransactionQuery filter, PagedQuery paging)
    {
        var page = await _wallets.GetTransactionsAsync(walletId, new WalletTransactionFilter
        {
            // The pickers choose local calendar days; rows are stored in UTC.
            FromUtc = filter.From is { } f ? AppTime.LocalDayStartUtc(f.ToDateTime(TimeOnly.MinValue)) : null,
            ToUtc = filter.To is { } t ? AppTime.LocalDayStartUtc(t.ToDateTime(TimeOnly.MinValue).AddDays(1)).AddTicks(-1) : null,
            Type = ParseType(filter.Type),
            IsChecked = filter.Status?.ToLowerInvariant() switch { "checked" => true, "unchecked" => false, _ => null },
            CurrencyId = filter.CurrencyId,
            Search = paging.Q,
        }, paging.Skip, paging.PageSize);

        var items = page.Rows.Select(r => ToDto(r, page.ReceiptNumbers)).ToList();
        return PagedResult<WalletTransactionDto>.Of(items, page.Total, paging);
    }

    public async Task<WalletTransactionDto> AddMovementAsync(int walletId, WalletMovementRequest request, int userId)
    {
        var type = ParseType(request.Type);
        if (type is null || !ManualTypes.Contains(type.Value))
            throw new ArgumentException("Pick what kind of movement this is.", "type");

        var amount = Math.Round(request.Amount, 2);
        var moneyIn = type switch
        {
            WalletTransactionType.Deposit => true,
            WalletTransactionType.Adjustment => request.MoneyIn,
            _ => false,
        };

        DateTime? occurredAt = null;
        if (request.Date is { } date)
        {
            var today = DateOnly.FromDateTime(DateTime.UtcNow.UtcToLocal());
            if (date > today) throw new ArgumentException("The date cannot be in the future.", "date");
            // An earlier day is recorded at midday of that day, so it never slides into the day before or after when shown in local time.
            if (date < today) occurredAt = date.ToDateTime(new TimeOnly(12, 0)).LocalToUtc();
        }

        // A Whish payment to a known supplier is a payment voucher: it lowers what the shop owes them, in the same transaction as the
        // wallet row (before, the wallet showed the money out and the supplier still showed it owed).
        if (type == WalletTransactionType.SupplierPayment && request.SupplierId is { } supplierId && _vouchers is not null)
        {
            var voucher = await _vouchers.PaySupplierAsync(supplierId,
                new Application.IServices.Finance.NewVoucher(amount, request.CurrencyId, Core.Entities.Finance.VoucherMethod.Whish, request.Reference, request.Notes),
                userId, walletId, occurredAt);
            var paid = await _wallets.GetTransactionAsync(walletId, voucher.WalletTransactionId ?? 0);
            return ToDto(paid.Rows.First(), paid.ReceiptNumbers);
        }

        var row = await _wallets.AddMovementAsync(walletId, new WalletMovement(type.Value, moneyIn ? amount : -amount, request.CurrencyId,
            request.Reference, request.Notes, request.SupplierId, occurredAt), userId);

        // Read back with its currency, user and supplier filled in.
        var page = await _wallets.GetTransactionAsync(walletId, row.Id);
        var saved = page.Rows.FirstOrDefault() ?? row;
        return ToDto(saved, page.ReceiptNumbers);
    }

    public Task<int> SetCheckedAsync(int walletId, WalletCheckRequest request, int userId) =>
        _wallets.SetCheckedAsync(walletId, request.Ids.Distinct().ToList(), request.Checked, userId);

    private async Task<WalletDto> ToDtoAsync(Wallet wallet)
    {
        var balances = await _wallets.GetBalancesAsync(wallet.Id);
        return new WalletDto
        {
            Id = wallet.Id,
            Name = wallet.Name,
            Provider = wallet.Provider.ToString(),
            AccountNumber = wallet.AccountNumber,
            PaymentMethodId = wallet.PaymentMethodId,
            PaymentMethodName = wallet.PaymentMethod?.Name ?? string.Empty,
            IsActive = wallet.IsActive,
            Online = new WalletOnlineDto
            {
                Mode = wallet.OnlineMode.ToString(),
                Channel = wallet.ApiChannel,
                WebsiteUrl = wallet.ApiWebsiteUrl,
                HasSecret = !string.IsNullOrWhiteSpace(wallet.ApiSecret),
                Ready = WalletPaymentService.CredentialsOf(wallet) is not null,
                IncludedInPlan = _license.GetState().Includes(Common.Licensing.ProFeature.OnlinePayments),
                PaidWithoutSale = (await _payments.GetPaidWithoutSaleAsync(wallet.Id)).Select(p => new UnusedWalletPaymentDto
                {
                    Id = p.Id,
                    ExternalId = p.ExternalId.ToString(),
                    Amount = p.Amount,
                    CurrencyNotation = p.Currency?.Notation ?? p.CurrencyCode,
                    PayerPhone = p.PayerPhone,
                    PaidAt = p.CompletedAt,
                }).ToList(),
            },
            Balances = balances.Select(b => new WalletBalanceDto
            {
                CurrencyId = b.CurrencyId,
                CurrencyCode = b.CurrencyCode,
                CurrencyNotation = b.CurrencyNotation,
                Balance = b.Balance,
                UncheckedCount = b.UncheckedCount,
                UncheckedAmount = b.UncheckedAmount,
            }).ToList(),
        };
    }

    private static WalletTransactionDto ToDto(WalletTransaction t, IReadOnlyDictionary<int, string> receipts) => new()
    {
        Id = t.Id,
        Type = t.Type.ToString(),
        Amount = t.Amount,
        CurrencyId = t.CurrencyId,
        CurrencyNotation = t.Currency?.Notation ?? string.Empty,
        Reference = t.Reference,
        Notes = t.Notes,
        OrderId = t.OrderId,
        ReceiptNumber = t.OrderId is { } orderId ? receipts.GetValueOrDefault(orderId) : null,
        SupplierId = t.SupplierId,
        SupplierName = t.Supplier?.Name,
        UserName = t.User is null ? string.Empty : FullName(t.User),
        OccurredAt = t.OccurredAt,
        IsChecked = t.IsChecked,
        CheckedAt = t.CheckedAt,
    };

    private static string FullName(Core.Entities.Users.User user)
    {
        var name = $"{user.FirstName} {user.LastName}".Trim();
        return name.Length > 0 ? name : user.Username;
    }

    private static WalletTransactionType? ParseType(string? text) =>
        Enum.TryParse<WalletTransactionType>(text, ignoreCase: true, out var type) && Enum.IsDefined(type) ? type : null;
}
