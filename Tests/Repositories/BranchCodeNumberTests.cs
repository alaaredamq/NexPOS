using Application.Services.Sales;
using Core.Entities.Sales;
using Infrastructure.Data;
using Infrastructure.Repositories.Sales;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tests.TestHelpers;
using Xunit;

namespace Tests.Repositories;

/// <summary>
/// Each branch numbers its sales with its own two digits (01-000001 at the first, 02-000001 at the second) and puts its code in front of
/// its invoice numbers (B2-INV-2026-000001), so two branches never issue the same number; the first branch's invoices have no code. The code comes from Coduo Cloud on the branch's
/// check-in (docs/online/BRANCHES-PLAN.md, phase 3) and is kept in the shop's own database.
/// </summary>
public class BranchCodeNumberTests : IDisposable
{
    private readonly SqliteInMemoryDbContextFactory _dbFactory = new();
    private readonly IServiceProvider _services = new ServiceCollection().BuildServiceProvider();

    public void Dispose() => _dbFactory.Dispose();

    private static SqliteConnection Raw(ErpDbContext context)
    {
        var connection = (SqliteConnection)context.Database.GetDbConnection();
        if (connection.State != System.Data.ConnectionState.Open) connection.Open();
        return connection;
    }

    private static async Task<int> AddReceiptAsync(ErpDbContext context, string number)
    {
        await context.Database.ExecuteSqlRawAsync("PRAGMA foreign_keys = OFF;"); // about numbering, not orders
        var receipt = new Receipt(number, orderId: 0, customerId: null, cashierId: 1, 1m, 0m, 0m, 1m, paymentMethodId: 1, currencyId: 1)
        {
            ReceiptDate = new DateTime(2026, 10, 24, 9, 0, 0, DateTimeKind.Utc),
        };
        context.Receipts.Add(receipt);
        await context.SaveChangesAsync();
        return receipt.Id;
    }

    [Fact]
    public async Task The_first_branch_keeps_its_numbers_as_they_are()
    {
        await using var context = _dbFactory.CreateContext();
        Assert.Null(await BranchCode.ReadAsync(context));
        Assert.Equal("01-000001", await new ReceiptRepository(context, _services).GenerateNextReceiptNumberAsync());
        var id = await AddReceiptAsync(context, "01-000001");
        Assert.Equal("INV-2026-000001", await new InvoiceNumbers(context).IssueAsync(id));
    }

    [Fact]
    public async Task A_further_branch_puts_its_code_in_front_and_starts_its_own_sequence()
    {
        await using var context = _dbFactory.CreateContext();
        await AddReceiptAsync(context, "01-000001"); // sold before the branch heard its code
        Assert.True(BranchCode.Save(Raw(context), "B2"));
        Assert.Equal("B2", await BranchCode.ReadAsync(context));

        var repo = new ReceiptRepository(context, _services);
        Assert.Equal("02-000001", await repo.GenerateNextReceiptNumberAsync());
        await AddReceiptAsync(context, "02-000001");
        Assert.Equal("02-000002", await repo.GenerateNextReceiptNumberAsync());

        var id = await AddReceiptAsync(context, "02-000002");
        Assert.Equal("B2-INV-2026-000001", await new InvoiceNumbers(context).IssueAsync(id));
        Assert.Equal("B2-INV-2026-000001", await new InvoiceNumbers(context).IssueAsync(id)); // the same sale keeps its number
    }

    [Fact]
    public async Task Only_a_code_of_the_expected_shape_is_kept_and_a_kept_code_is_not_lost()
    {
        await using var context = _dbFactory.CreateContext();
        var raw = Raw(context);
        Assert.True(BranchCode.Save(raw, "b3"));
        Assert.False(BranchCode.Save(raw, "B3")); // already that
        Assert.False(BranchCode.Save(raw, null)); // the cloud said nothing: keep it
        Assert.False(BranchCode.Save(raw, "B3-'; DROP TABLE Receipts; --"));
        Assert.False(BranchCode.Save(raw, "X9"));
        Assert.Equal("B3", await BranchCode.ReadAsync(context));
        Assert.Equal("B3-", BranchCode.Prefix("B3"));
        Assert.Equal("", BranchCode.Prefix("Hamra"));
    }
}
