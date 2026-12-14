using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class MoneyVouchers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "CurrencyAmount",
                table: "SupplierDebtTransactions",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CurrencyId",
                table: "SupplierDebtTransactions",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "VoucherId",
                table: "SupplierDebtTransactions",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "CurrencyAmount",
                table: "CustomerDebtTransactions",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CurrencyId",
                table: "CustomerDebtTransactions",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "VoucherId",
                table: "CustomerDebtTransactions",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "MoneyVouchers",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Kind = table.Column<int>(type: "INTEGER", nullable: false),
                    Sequence = table.Column<int>(type: "INTEGER", nullable: false),
                    VoucherDate = table.Column<DateTime>(type: "TEXT", nullable: false),
                    CustomerId = table.Column<int>(type: "INTEGER", nullable: true),
                    SupplierId = table.Column<int>(type: "INTEGER", nullable: true),
                    Amount = table.Column<decimal>(type: "TEXT", nullable: false),
                    CurrencyId = table.Column<int>(type: "INTEGER", nullable: false),
                    AccountAmount = table.Column<decimal>(type: "TEXT", nullable: false),
                    LbpRate = table.Column<decimal>(type: "TEXT", nullable: true),
                    Method = table.Column<int>(type: "INTEGER", nullable: false),
                    Reference = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    Notes = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    CashDropId = table.Column<int>(type: "INTEGER", nullable: true),
                    WalletTransactionId = table.Column<int>(type: "INTEGER", nullable: true),
                    LedgerEntryId = table.Column<int>(type: "INTEGER", nullable: false),
                    UserId = table.Column<int>(type: "INTEGER", nullable: false),
                    IsCancelled = table.Column<bool>(type: "INTEGER", nullable: false),
                    CancelledAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    CancelledByUserId = table.Column<int>(type: "INTEGER", nullable: true),
                    CancelReason = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MoneyVouchers", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MoneyVouchers_Currencies_CurrencyId",
                        column: x => x.CurrencyId,
                        principalTable: "Currencies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MoneyVouchers_Customers_CustomerId",
                        column: x => x.CustomerId,
                        principalTable: "Customers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MoneyVouchers_Suppliers_SupplierId",
                        column: x => x.SupplierId,
                        principalTable: "Suppliers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MoneyVouchers_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_MoneyVouchers_CurrencyId",
                table: "MoneyVouchers",
                column: "CurrencyId");

            migrationBuilder.CreateIndex(
                name: "IX_MoneyVouchers_CustomerId",
                table: "MoneyVouchers",
                column: "CustomerId");

            migrationBuilder.CreateIndex(
                name: "IX_MoneyVouchers_Kind_Sequence",
                table: "MoneyVouchers",
                columns: new[] { "Kind", "Sequence" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MoneyVouchers_SupplierId",
                table: "MoneyVouchers",
                column: "SupplierId");

            migrationBuilder.CreateIndex(
                name: "IX_MoneyVouchers_UserId",
                table: "MoneyVouchers",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_MoneyVouchers_VoucherDate",
                table: "MoneyVouchers",
                column: "VoucherDate");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "MoneyVouchers");

            migrationBuilder.DropColumn(
                name: "CurrencyAmount",
                table: "SupplierDebtTransactions");

            migrationBuilder.DropColumn(
                name: "CurrencyId",
                table: "SupplierDebtTransactions");

            migrationBuilder.DropColumn(
                name: "VoucherId",
                table: "SupplierDebtTransactions");

            migrationBuilder.DropColumn(
                name: "CurrencyAmount",
                table: "CustomerDebtTransactions");

            migrationBuilder.DropColumn(
                name: "CurrencyId",
                table: "CustomerDebtTransactions");

            migrationBuilder.DropColumn(
                name: "VoucherId",
                table: "CustomerDebtTransactions");
        }
    }
}
