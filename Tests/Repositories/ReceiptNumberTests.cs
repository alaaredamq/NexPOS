using Core.Entities.Sales;
using Infrastructure.Data;
using Infrastructure.Repositories.Sales;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tests.TestHelpers;
using Xunit;

namespace Tests.Repositories;

/// <summary>
/// Sale numbers are the branch's two digits and its own six-digit serial (01-002362), and the order carries its receipt's number
/// (<see cref="SaleNumbers"/>). The serial goes by the numbers already issued, never by dates: the old daily numbers looked for "today's
/// receipts" by a UTC date window, missed the ones issued just after local midnight, handed a number out twice, and the sale then had no
/// receipt. Deleted and void receipts keep their numbers, because the unique index covers them.
/// </summary>
public class ReceiptNumberTests : IDisposable
{
    private readonly SqliteInMemoryDbContextFactory _dbFactory = new();
    private readonly IServiceProvider _services = new ServiceCollection().BuildServiceProvider();

    public void Dispose() => _dbFactory.Dispose();

    private ErpDbContext? _context;

    private async Task<ReceiptRepository> RepoWith(params (string Number, bool Deleted, bool Void)[] existing)
    {
        _context = _dbFactory.CreateContext();
        var orderId = 100;
        foreach (var (number, deleted, isVoid) in existing)
        {
            // cashier/payment-method/currency ids come from the seed data HasData creates
            _context.Receipts.Add(new Receipt(number, orderId: orderId++, customerId: null, cashierId: 1, 1m, 0m, 0m, 1m, paymentMethodId: 1, currencyId: 1)
            {
                ReceiptDate = new DateTime(2026, 10, 24, 9, 0, 0, DateTimeKind.Utc), IsDeleted = deleted, IsVoid = isVoid
            });
        }

        if (existing.Length > 0)
        {
            await _context.Database.ExecuteSqlRawAsync("PRAGMA foreign_keys = OFF;"); // these tests are about numbering, not orders
            await _context.SaveChangesAsync();
        }

        return new ReceiptRepository(_context, _services);
    }

    [Fact]
    public async Task NoReceiptsYet_StartsAtOne()
    {
        var repo = await RepoWith();
        Assert.Equal("01-000001", await repo.GenerateNextReceiptNumberAsync());
    }

    [Fact]
    public async Task ContinuesTheSerial_AndNeverRestartsByDay()
    {
        var repo = await RepoWith(("01-000001", false, false), ("01-000002", false, false), ("01-002361", false, false));
        Assert.Equal("01-002362", await repo.GenerateNextReceiptNumberAsync());
    }

    [Fact]
    public async Task OlderDailyNumbers_AreLeftAsTheyAre_AndTheSerialStartsAtOne()
    {
        // A shop that sold before this numbering: its printed RCP-... receipts keep their numbers.
        var repo = await RepoWith(("RCP-20261024-001", false, false), ("RCP-20261024-002", false, false), ("B2-RCP-20261024-009", false, false));
        Assert.Equal("01-000001", await repo.GenerateNextReceiptNumberAsync());
    }

    [Fact]
    public async Task SoftDeletedAndVoidReceiptsKeepTheirNumbers()
    {
        // The deleted one is deliberately the highest: skipping deleted rows would hand out 000003 again.
        var repo = await RepoWith(
            ("01-000001", Deleted: false, Void: false),
            ("01-000002", Deleted: false, Void: true),
            ("01-000003", Deleted: true, Void: false));

        Assert.Equal("01-000004", await repo.GenerateNextReceiptNumberAsync());
    }

    [Fact]
    public async Task PastNineHundredNinetyNineThousand_GrowsADigit_AndDoesNotRepeat()
    {
        // As text "01-999999" sorts after "01-1000000"; going by the highest text would restart at 1000000 forever.
        var repo = await RepoWith(("01-999998", false, false), ("01-999999", false, false), ("01-1000000", false, false));
        Assert.Equal("01-1000001", await repo.GenerateNextReceiptNumberAsync());
    }

    [Fact]
    public async Task AnotherBranchsNumbers_AreIgnored()
    {
        var repo = await RepoWith(("02-000040", false, false), ("01-000007", false, false));
        Assert.Equal("01-000008", await repo.GenerateNextReceiptNumberAsync());
    }

    [Fact]
    public async Task AMalformedNumberWithTheSamePrefix_DoesNotBreakNumbering()
    {
        var repo = await RepoWith(("01-000002", false, false), ("01-MANUAL1", false, false));
        Assert.Equal("01-000003", await repo.GenerateNextReceiptNumberAsync());
    }

    [Fact]
    public async Task ConsecutiveCalls_ThroughTheRealSaveFlow_NeverCollide()
    {
        var context = _dbFactory.CreateContext();
        await context.Database.ExecuteSqlRawAsync("PRAGMA foreign_keys = OFF;");
        var repo = new ReceiptRepository(context, _services);

        var issued = new List<string>();
        for (var i = 0; i < 25; i++)
        {
            var number = await repo.GenerateNextReceiptNumberAsync();
            context.Receipts.Add(new Receipt(number, orderId: 0, null, 1, 1m, 0m, 0m, 1m, 1, 1)
            {
                // across local midnight, which is what broke the daily numbers
                ReceiptDate = new DateTime(2026, 10, 23, 21, 23, 0, DateTimeKind.Utc).AddHours(i)
            });
            await context.SaveChangesAsync(); // would throw "UNIQUE constraint failed: Receipts.ReceiptNumber" on a repeat
            issued.Add(number);
        }

        Assert.Equal(25, issued.Distinct().Count());
        Assert.Equal("01-000025", issued[^1]);
    }

    [Fact]
    public async Task TheOrderCarriesItsReceiptsNumber_AndAnOrderWithoutOneKeepsItsId()
    {
        await RepoWith(("01-000005", false, false), ("RCP-20261024-003", false, false)); // orders 100 and 101

        var numbers = await SaleNumbers.OfOrdersAsync(_context!, [100, 101, 42]);

        Assert.Equal("01-000005", numbers[100]);
        Assert.Equal("RCP-20261024-003", numbers[101]); // an older sale shows the number it was printed with
        Assert.Equal("ORD-000042", numbers[42]); // its receipt failed: the id, as before
    }

    [Theory]
    [InlineData(null, "01-000001")]
    [InlineData("B2", "02-000001")]
    [InlineData("b12", "12-000001")]
    [InlineData("nonsense", "01-000001")]
    public void TheBranchPart_IsItsNumberInTwoDigits(string? code, string expected)
        => Assert.Equal(expected, SaleNumbers.Format(code, 1));
}
