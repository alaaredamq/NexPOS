using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Infrastructure.Migrations
{
    /// <summary>
    /// Packs stop having a stock of their own (see <c>PackStock</c>). The packs a shop had counted are added to their single product once
    /// (5 six-packs = 30 bottles), with a line in its history, their expiry batches go with them, and each pack's figure becomes the number of
    /// whole packs the singles can fill. Data only: no table changes.
    /// </summary>
    public partial class PackStockFromSingle : Migration
    {
        private const string LinkedPack = "IsPack = 1 AND PackSize > 0 AND SingleProductId IS NOT NULL";

        /// <summary>The units in the packs made of product {0} ("Products" row of the outer statement).</summary>
        private const string UnitsInItsPacks =
            "(SELECT SUM(CAST(c.StockQuantity AS REAL) * c.PackSize) FROM Products c WHERE c.SingleProductId = Products.Id " +
            "AND c.IsPack = 1 AND c.PackSize > 0 AND c.IsDeleted = 0 AND CAST(c.StockQuantity AS REAL) > 0)";

        private const string Now = "strftime('%Y-%m-%d %H:%M:%f', 'now')";

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 1. A pack of packs (a carton of 6-packs) first becomes packs, so step 2 finds everything one level above the single.
            migrationBuilder.Sql(
                $"UPDATE Products SET StockQuantity = ROUND(CAST(StockQuantity AS REAL) + {UnitsInItsPacks}, 3), UpdatedAt = {Now} " +
                $"WHERE {LinkedPack} AND {UnitsInItsPacks} > 0;");
            migrationBuilder.Sql(
                $"UPDATE Products SET StockQuantity = '0.0' WHERE {LinkedPack} AND SingleProductId IN (SELECT Id FROM Products WHERE {LinkedPack});");

            // 2. The packs on hand join the single product. Type 1 = StockAdded.
            migrationBuilder.Sql(
                "INSERT INTO ProductHistories (ProductId, Type, QuantityChange, StockBefore, StockAfter, Reason, CreatedAt) " +
                $"SELECT Id, 1, ROUND({UnitsInItsPacks}, 3), StockQuantity, ROUND(CAST(StockQuantity AS REAL) + {UnitsInItsPacks}, 3), " +
                $"'Packs in stock, now counted as singles', {Now} FROM Products WHERE NOT ({LinkedPack}) AND {UnitsInItsPacks} > 0;");
            migrationBuilder.Sql(
                $"UPDATE Products SET StockQuantity = ROUND(CAST(StockQuantity AS REAL) + {UnitsInItsPacks}, 3), UpdatedAt = {Now} " +
                $"WHERE NOT ({LinkedPack}) AND {UnitsInItsPacks} > 0;");

            // 3. Expiry batches, and which sale took from them, follow the units (twice: a pack of packs is two steps away).
            for (var level = 0; level < 2; level++)
            {
                migrationBuilder.Sql(
                    "UPDATE ProductBatches SET Quantity = ROUND(CAST(Quantity AS REAL) * (SELECT PackSize FROM Products p WHERE p.Id = ProductBatches.ProductId), 3), " +
                    "InitialQuantity = ROUND(CAST(InitialQuantity AS REAL) * (SELECT PackSize FROM Products p WHERE p.Id = ProductBatches.ProductId), 3), " +
                    "ProductId = (SELECT SingleProductId FROM Products p WHERE p.Id = ProductBatches.ProductId) " +
                    $"WHERE ProductId IN (SELECT Id FROM Products WHERE {LinkedPack});");
                migrationBuilder.Sql(
                    "UPDATE ProductBatchAllocations SET Quantity = ROUND(CAST(Quantity AS REAL) * (SELECT PackSize FROM Products p WHERE p.Id = ProductBatchAllocations.ProductId), 3), " +
                    "ProductId = (SELECT SingleProductId FROM Products p WHERE p.Id = ProductBatchAllocations.ProductId) " +
                    $"WHERE ProductId IN (SELECT Id FROM Products WHERE {LinkedPack});");
            }

            // 4. Every pack now shows the whole packs its single can fill (again twice, for a pack of packs).
            for (var level = 0; level < 2; level++)
                migrationBuilder.Sql(
                    "UPDATE Products SET StockQuantity = (SELECT CAST(MAX(0, CAST(CAST(s.StockQuantity AS REAL) / Products.PackSize AS INTEGER)) AS REAL) " +
                    $"FROM Products s WHERE s.Id = Products.SingleProductId), UpdatedAt = {Now} " +
                    $"WHERE {LinkedPack} AND EXISTS (SELECT 1 FROM Products s WHERE s.Id = Products.SingleProductId);");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Nothing to undo in the tables, and which units used to be counted as packs is not kept.
        }
    }
}
