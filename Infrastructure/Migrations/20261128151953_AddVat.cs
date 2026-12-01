using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddVat : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "VatRatePercent",
                table: "StoreSettings",
                type: "TEXT",
                nullable: false,
                defaultValue: 11m);

            migrationBuilder.AddColumn<bool>(
                name: "VatRegistered",
                table: "StoreSettings",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<decimal>(
                name: "TaxAmountLbp",
                table: "Receipts",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "TaxIncluded",
                table: "Receipts",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "VatTreatment",
                table: "ReceiptItems",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "VatTreatment",
                table: "Products",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "VatTreatment",
                table: "ProductCategories",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.UpdateData(
                table: "ProductCategories",
                keyColumn: "Id",
                keyValue: 1,
                column: "VatTreatment",
                value: 0);

            migrationBuilder.UpdateData(
                table: "ProductCategories",
                keyColumn: "Id",
                keyValue: 2,
                column: "VatTreatment",
                value: 0);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "VatRatePercent",
                table: "StoreSettings");

            migrationBuilder.DropColumn(
                name: "VatRegistered",
                table: "StoreSettings");

            migrationBuilder.DropColumn(
                name: "TaxAmountLbp",
                table: "Receipts");

            migrationBuilder.DropColumn(
                name: "TaxIncluded",
                table: "Receipts");

            migrationBuilder.DropColumn(
                name: "VatTreatment",
                table: "ReceiptItems");

            migrationBuilder.DropColumn(
                name: "VatTreatment",
                table: "Products");

            migrationBuilder.DropColumn(
                name: "VatTreatment",
                table: "ProductCategories");
        }
    }
}
