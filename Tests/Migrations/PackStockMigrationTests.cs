using Core.Entities.Products;
using Infrastructure.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Xunit;

namespace Tests.Migrations;

/// <summary>A shop that counted its packs apart from the singles: the upgrade adds them to the singles once and loses nothing.</summary>
public class PackStockMigrationTests : IDisposable
{
    private const string Before = "20261213180852_AccountingBooks";

    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"nexpos-packs-{Guid.NewGuid():N}.db");

    private ErpDbContext CreateContext() => new(new DbContextOptionsBuilder<ErpDbContext>().UseSqlite($"Data Source={_dbPath}").Options);

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        File.Delete(_dbPath);
    }

    [Fact]
    public async Task Packs_on_hand_join_the_single_product()
    {
        int bottle, pack, carton, lone;
        using (var old = CreateContext())
        {
            await old.GetService<IMigrator>().MigrateAsync(Before);

            async Task<int> Add(string name, decimal stock, int? single = null, int? size = null)
            {
                var p = new Product
                {
                    Name = name, Barcode = name, SellingPrice = 1m, StockQuantity = stock, SupplierId = 1, CurrencyId = 1, CategoryId = 1, BrandId = 1,
                    IsActive = true, IsPack = single != null, SingleProductId = single, PackSize = size,
                };
                old.Products.Add(p);
                await old.SaveChangesAsync();
                return p.Id;
            }

            bottle = await Add("bottle", 10.5m);
            pack = await Add("six-pack", 5, bottle, 6);      // 30 bottles
            carton = await Add("carton", 2, pack, 4);        // 8 six-packs = 48 bottles
            lone = await Add("pencil", 7);
            old.ProductBatches.Add(new ProductBatch { ProductId = pack, ExpiryDate = new DateTime(2027, 1, 1), Quantity = 3, InitialQuantity = 4 });
            await old.SaveChangesAsync();
        }

        using (var upgrading = CreateContext()) await upgrading.Database.MigrateAsync();

        using var db = CreateContext();
        async Task<decimal> Stock(int id) => await db.Products.AsNoTracking().Where(p => p.Id == id).Select(p => p.StockQuantity).SingleAsync();
        Assert.Equal(88.5m, await Stock(bottle)); // 10.5 + 30 + 48
        Assert.Equal(14, await Stock(pack));
        Assert.Equal(3, await Stock(carton));
        Assert.Equal(7, await Stock(lone));

        var line = await db.ProductHistories.SingleAsync(h => h.ProductId == bottle);
        Assert.Equal((ProductHistoryType.StockAdded, 78m, 10.5m, 88.5m), (line.Type, line.QuantityChange, line.StockBefore, line.StockAfter));
        Assert.False(await db.ProductHistories.AnyAsync(h => h.ProductId == lone));

        var batch = await db.ProductBatches.SingleAsync();
        Assert.Equal((bottle, 18m, 24m), (batch.ProductId, batch.Quantity, batch.InitialQuantity));
    }
}
