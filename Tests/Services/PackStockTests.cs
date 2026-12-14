using Application.IServices.Base;
using Application.IServices.Products;
using Application.Services.Products;
using Core.Entities.Products;
using Core.ICache;
using Infrastructure.Data;
using Infrastructure.Repositories.Products;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Tests.TestHelpers;
using Xunit;

namespace Tests.Services;

/// <summary>
/// A pack has no stock of its own: selling, receiving or correcting it moves the single product, and its own figure is always the number of
/// whole packs the singles can fill.
/// </summary>
public class PackStockTests : IDisposable
{
    private readonly SqliteInMemoryDbContextFactory _dbFactory = new();

    public void Dispose() => _dbFactory.Dispose();

    private static Product New(string name, decimal stock, int? packOf = null, int? size = null) => new()
    {
        Name = name, Barcode = "PK-" + Guid.NewGuid().ToString("N")[..10], SellingPrice = 5m, CostPrice = 2m, StockQuantity = stock,
        SupplierId = 1, CurrencyId = 1, CategoryId = 1, BrandId = 1, IsActive = true, IsPack = packOf != null, PackSize = size, SingleProductId = packOf,
    };

    private static ProductRepository Repo(ErpDbContext db) => new(db, new ServiceCollection().BuildServiceProvider());

    private static ProductService Service(ErpDbContext db)
        => new(Repo(db), Mock.Of<ICurrencyConversionService>(), Mock.Of<ICacheService>(), TestProductHistory.Create(db));

    private async Task<decimal> Stock(int id)
    {
        using var fresh = _dbFactory.CreateContext();
        return await fresh.Products.Where(p => p.Id == id).Select(p => p.StockQuantity).SingleAsync();
    }

    private static async Task<(Product Single, Product Pack)> BottleAndSixPack(ErpDbContext db, decimal bottles)
    {
        var service = Service(db);
        var single = await service.CreateAsync(New("Bottle", bottles));
        // Whatever stock a new pack is given is ignored.
        var pack = await service.CreateAsync(New("Six-pack", 99, single.Id, 6));
        return (single, pack);
    }

    [Fact]
    public async Task A_new_pack_holds_as_many_whole_packs_as_the_singles_can_fill()
    {
        using var db = _dbFactory.CreateContext();
        var (single, pack) = await BottleAndSixPack(db, 20);

        Assert.Equal(3, await Stock(pack.Id));
        Assert.Equal(3, pack.StockQuantity); // the copy handed back too, not only the row
        Assert.Equal(20, await Stock(single.Id));
    }

    [Fact]
    public async Task Selling_and_returning_a_pack_moves_the_singles_and_selling_singles_recounts_the_pack()
    {
        using var db = _dbFactory.CreateContext();
        var (single, pack) = await BottleAndSixPack(db, 20);
        var repo = Repo(db);

        Assert.True(await repo.TryDeductStockAsync(pack.Id, 2));
        Assert.Equal(8, await Stock(single.Id));
        Assert.Equal(1, await Stock(pack.Id));

        Assert.True(await repo.TryDeductStockAsync(single.Id, 3));
        Assert.Equal(5, await Stock(single.Id));
        Assert.Equal(0, await Stock(pack.Id));

        Assert.False(await repo.TryDeductStockAsync(pack.Id, 1)); // 5 bottles do not make a six-pack
        Assert.Equal(5, await Stock(single.Id));

        Assert.True(await repo.RestoreStockAsync(pack.Id, 2));
        Assert.Equal(17, await Stock(single.Id));
        Assert.Equal(2, await Stock(pack.Id));

        Assert.True(await repo.ForceDeductStockAsync(pack.Id, 4)); // "sell anyway" stops at zero
        Assert.Equal(0, await Stock(single.Id));
        Assert.Equal(0, await Stock(pack.Id));
    }

    [Fact]
    public async Task A_carton_of_six_packs_leads_to_the_bottle()
    {
        using var db = _dbFactory.CreateContext();
        var (single, pack) = await BottleAndSixPack(db, 60);
        var carton = await Service(db).CreateAsync(New("Carton", 0, pack.Id, 4));
        Assert.Equal(2, await Stock(carton.Id)); // 60 / 24

        Assert.True(await Repo(db).TryDeductStockAsync(carton.Id, 1));

        Assert.Equal(36, await Stock(single.Id));
        Assert.Equal(6, await Stock(pack.Id));
        Assert.Equal(1, await Stock(carton.Id));
    }

    [Fact]
    public async Task Correcting_either_stock_by_hand_keeps_both_right_and_both_histories_say_so()
    {
        using var db = _dbFactory.CreateContext();
        var (single, pack) = await BottleAndSixPack(db, 20);
        var service = Service(db);

        // Two more packs, as the inventory page does it: the tracked product is edited and handed back.
        var edited = await service.GetByIdAsync(pack.Id);
        edited.StockQuantity += 2;
        await service.UpdateAsync(pack.Id, edited, new ProductChangeContext(ProductHistoryType.StockAdded, "found in the back"));
        Assert.Equal(32, await Stock(single.Id));
        Assert.Equal(5, await Stock(pack.Id));

        var bottles = await service.GetByIdAsync(single.Id);
        Assert.Equal(32, bottles.StockQuantity);
        bottles.StockQuantity = 13;
        await service.UpdateAsync(single.Id, bottles);
        Assert.Equal(2, await Stock(pack.Id));

        using var fresh = _dbFactory.CreateContext();
        var line = await fresh.ProductHistories.SingleAsync(h => h.ProductId == single.Id && h.Type == ProductHistoryType.StockAdded);
        Assert.Equal((12m, 20m, 32m), (line.QuantityChange, line.StockBefore, line.StockAfter));
        Assert.Equal("2 x Six-pack - found in the back", line.Reason);
        var packLine = await fresh.ProductHistories.SingleAsync(h => h.ProductId == pack.Id && h.Type == ProductHistoryType.StockAdded);
        Assert.Equal((2m, 3m, 5m), (packLine.QuantityChange, packLine.StockBefore, packLine.StockAfter));
    }

    [Fact]
    public async Task Packs_received_with_an_expiry_date_are_singles_with_that_date()
    {
        using var db = _dbFactory.CreateContext();
        var (single, pack) = await BottleAndSixPack(db, 0);
        await Repo(db).RestoreStockAsync(pack.Id, 5);
        var batches = new ExpiryBatchService(db);

        await batches.AddAsync(pack.Id, new DateOnly(2027, 5, 1), 5);

        var expiry = await batches.ForProductAsync(single.Id);
        Assert.Equal(30, Assert.Single(expiry!.Batches).Quantity);
        Assert.Equal(0, expiry.Undated);
    }

    [Theory]
    [InlineData("m2")]
    [InlineData("SQM")]
    [InlineData("m\u00b2")]
    public void The_square_meter_is_stored_one_way_however_it_is_typed(string typed)
    {
        Assert.Equal(ProductUnit.SquareMeter, ProductUnit.Normalize(typed));
        Assert.True(ProductUnit.IsAreaUnit(typed));
        Assert.True(ProductUnit.RequiresDecimalQuantity(typed));
    }

    [Fact]
    public void The_retired_units_are_not_offered_but_stay_valid()
    {
        Assert.Equal(new[] { "piece", "kg", "liter", "m\u00b2" }, ProductUnit.GetOfferedUnits());
        Assert.All(new[] { "box", "pack", "lb", "gallon" }, u => Assert.True(ProductUnit.IsValidUnit(u)));
        Assert.Equal("box", ProductUnit.Normalize("box"));
    }
}
