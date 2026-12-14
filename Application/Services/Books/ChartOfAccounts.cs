using Core.Entities.Books;
using Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Application.Services.Books;

/// <summary>
/// The accounts the app posts to, after the Lebanese general chart of accounts (Decree 4665/1983). Each has a role the posting finds it by;
/// the number and names are only the starting point, and the accountant may change them. Accounts the shop already has are never touched.
/// </summary>
public static class ChartOfAccounts
{
    public sealed record Seed(string Role, string Code, string NameEn, string NameAr, int Class, AccountKind Kind);

    public const string Capital = "capital", Owner = "owner", Retained = "retained", Result = "result";
    public const string Stock = "stock", Suppliers = "suppliers", Customers = "customers", VatDeductible = "vatDeductible", VatCollected = "vatCollected";
    public const string Suspense = "suspense", Cheques = "cheques", Bank = "bank", Cards = "cards", Wallet = "wallet", Cash = "cash", Transfers = "transfers";
    public const string CostOfSales = "cogs", WalletFees = "walletFees", Donations = "donations", CashShort = "cashShort";
    public const string Sales = "sales", SalesReturns = "salesReturns", CashOver = "cashOver";

    /// <summary>"expense:Rent": the account of an expense category; categories without one of their own go to "Other".</summary>
    public static string ExpenseRole(string? category) => $"expense:{category}";

    public static readonly IReadOnlyList<Seed> Seeds =
    [
        new(Capital, "101", "Capital", "رأس المال", 1, AccountKind.Equity),
        new(Owner, "108", "Owner's current account", "الحساب الجاري لصاحب المؤسسة", 1, AccountKind.Equity),
        new(Retained, "110", "Retained earnings", "النتائج المدورة", 1, AccountKind.Equity),
        new(Result, "120", "Result for the year", "نتيجة السنة المالية", 1, AccountKind.Equity),
        new(Stock, "370", "Goods for resale", "بضائع", 3, AccountKind.Asset),
        new(Suppliers, "401", "Suppliers", "الموردون", 4, AccountKind.Liability),
        new(Customers, "411", "Customers", "الزبائن", 4, AccountKind.Asset),
        new(VatDeductible, "4426", "VAT deductible", "الضريبة على القيمة المضافة القابلة للحسم", 4, AccountKind.Asset),
        new(VatCollected, "4427", "VAT collected", "الضريبة على القيمة المضافة المحصلة", 4, AccountKind.Liability),
        new(Suspense, "471", "Suspense, to classify", "حساب انتظار، للتصنيف", 4, AccountKind.Asset),
        new(Cheques, "511", "Cheques to collect", "شيكات برسم التحصيل", 5, AccountKind.Asset),
        new(Bank, "512", "Bank", "المصرف", 5, AccountKind.Asset),
        new(Cards, "514", "Card payments to collect", "مدفوعات البطاقات قيد التحصيل", 5, AccountKind.Asset),
        new(Wallet, "517", "Whish wallet", "محفظة Whish", 5, AccountKind.Asset),
        new(Cash, "531", "Cash", "الصندوق", 5, AccountKind.Asset),
        new(Transfers, "581", "Internal transfers", "تحويلات داخلية", 5, AccountKind.Asset),
        new(CostOfSales, "6037", "Cost of goods sold (change in stock)", "كلفة البضاعة المباعة (تغير المخزون)", 6, AccountKind.Expense),
        new(ExpenseRole("Rent"), "621", "Rent", "الإيجار", 6, AccountKind.Expense),
        new(ExpenseRole("Electricity & generator"), "622", "Electricity and generator", "الكهرباء والمولد", 6, AccountKind.Expense),
        new(ExpenseRole("Water"), "623", "Water", "المياه", 6, AccountKind.Expense),
        new(ExpenseRole("Internet & phone"), "624", "Internet and phone", "الإنترنت والهاتف", 6, AccountKind.Expense),
        new(ExpenseRole("Transport & fuel"), "625", "Transport and fuel", "النقل والمحروقات", 6, AccountKind.Expense),
        new(ExpenseRole("Maintenance & repairs"), "626", "Maintenance and repairs", "الصيانة والتصليحات", 6, AccountKind.Expense),
        new(ExpenseRole("Cleaning & supplies"), "6261", "Cleaning and supplies", "التنظيف واللوازم", 6, AccountKind.Expense),
        new(WalletFees, "627", "Bank and wallet fees", "عمولات مصرفية", 6, AccountKind.Expense),
        new(ExpenseRole("Marketing"), "628", "Marketing", "الدعاية والإعلان", 6, AccountKind.Expense),
        new(ExpenseRole("Other"), "629", "Other expenses", "مصاريف أخرى", 6, AccountKind.Expense),
        new(Donations, "6238", "Donations", "التبرعات", 6, AccountKind.Expense),
        new(ExpenseRole("Fees & taxes"), "635", "Fees and taxes", "الرسوم والضرائب", 6, AccountKind.Expense),
        new(ExpenseRole("Salaries"), "641", "Salaries", "الرواتب والأجور", 6, AccountKind.Expense),
        new(CashShort, "658", "Cash short", "عجز الصندوق", 6, AccountKind.Expense),
        new(Sales, "701", "Sales of goods", "مبيعات البضائع", 7, AccountKind.Income),
        new(SalesReturns, "709", "Returns on sales", "مردودات المبيعات", 7, AccountKind.Income),
        new(CashOver, "758", "Cash over", "فائض الصندوق", 7, AccountKind.Income),
    ];

    /// <summary>Adds the accounts the shop does not have yet (by role); a number already taken gets a free one after it.</summary>
    public static async Task<Dictionary<string, LedgerAccount>> EnsureAsync(ErpDbContext db)
    {
        var accounts = await db.LedgerAccounts.ToListAsync();
        var codes = accounts.Select(a => a.Code).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var added = false;
        foreach (var seed in Seeds.Where(s => accounts.All(a => a.Role != s.Role)))
        {
            var code = seed.Code;
            for (var n = 1; codes.Contains(code); n++) code = $"{seed.Code}{n}";
            var account = new LedgerAccount { Role = seed.Role, Code = code, NameEn = seed.NameEn, NameAr = seed.NameAr, Class = seed.Class, Kind = seed.Kind };
            db.LedgerAccounts.Add(account);
            accounts.Add(account);
            codes.Add(code);
            added = true;
        }
        if (added) await db.SaveChangesAsync();
        return accounts.Where(a => a.Role != null).ToDictionary(a => a.Role!);
    }
}
