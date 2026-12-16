using Infrastructure.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Xunit;

namespace Tests.Migrations;

/// <summary>
/// What a brand-new shop's database starts with: no sample customer, categories or contact details, only the one category and
/// supplier a product cannot do without. A shop that already started with the old sample rows keeps them.
/// </summary>
public class NewShopSeedTests : IDisposable
{
    private const string Baseline = "20260922172747_InitialBaseline";

    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"nexpos-newshop-{Guid.NewGuid():N}.db");

    private ErpDbContext CreateContext() => new(new DbContextOptionsBuilder<ErpDbContext>().UseSqlite($"Data Source={_dbPath}").Options);

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        File.Delete(_dbPath);
    }

    [Fact]
    public async Task A_new_shop_starts_without_sample_rows()
    {
        using (var fresh = CreateContext()) await fresh.Database.MigrateAsync();

        using var db = CreateContext();
        Assert.False(await db.Customers.IgnoreQueryFilters().AnyAsync());
        Assert.False(await db.AppSettings.AnyAsync(s => s.Name == "SiteName"));

        // Quick-add files a product under category 1 and supplier 1, and the Excel import falls back on "No Supplier".
        var category = await db.ProductCategories.SingleAsync();
        Assert.Equal((1, "General", null), (category.Id, category.Name, category.Description));
        var supplier = await db.Suppliers.IgnoreQueryFilters().SingleAsync();
        Assert.Equal((1, "No Supplier", true), (supplier.Id, supplier.Name, supplier.IsActive));
        Assert.Equal((null, null, null, null), (supplier.Email, supplier.Phone, supplier.Address, supplier.City));
    }

    [Fact]
    public async Task A_shop_that_already_has_the_old_sample_rows_keeps_them()
    {
        using (var old = CreateContext())
        {
            await old.GetService<IMigrator>().MigrateAsync(Baseline);
            // The rows the baseline used to insert.
            await old.Database.ExecuteSqlRawAsync(
                """
                UPDATE ProductCategories SET Name = 'Electronics', Description = 'Electronic devices' WHERE Id = 1;
                INSERT INTO ProductCategories (Id, CreatedAt, Description, IsActive, Name) VALUES (2, '2025-01-01 00:00:00', 'Apparel and garments', 1, 'Clothing');
                UPDATE Suppliers SET Name = 'Default Supplier', Phone = '12345678' WHERE Id = 1;
                INSERT INTO Customers (Id, CreatedAt, Dept, Email, FirstName, IsActive, IsDeleted, LastName) VALUES (1, '2025-01-01 00:00:00', '0.0', 'sample@example.com', 'Sample', 1, 0, 'Customer');
                """);
        }

        using (var upgrading = CreateContext()) await upgrading.Database.MigrateAsync();

        using var db = CreateContext();
        Assert.Equal(["Electronics", "Clothing"], await db.ProductCategories.OrderBy(c => c.Id).Select(c => c.Name).ToListAsync());
        Assert.Equal("12345678", (await db.Suppliers.SingleAsync(s => s.Name == "Default Supplier")).Phone);
        Assert.Equal("Sample", (await db.Customers.SingleAsync()).FirstName);
    }

    /// <summary>The seed is written in three places (model, baseline, snapshot); if they disagree, the next migration would edit every shop's rows.</summary>
    [Fact]
    public void The_model_and_the_snapshot_agree()
    {
        using var db = CreateContext();
        Assert.False(db.Database.HasPendingModelChanges());
    }
}
