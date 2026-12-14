using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class CashPerCurrency : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "CurrencyAmount",
                table: "CashDrop",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CurrencyId",
                table: "CashDrop",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "CashDrawerCounts",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    CashDrawerSessionId = table.Column<int>(type: "INTEGER", nullable: false),
                    CurrencyId = table.Column<int>(type: "INTEGER", nullable: false),
                    Opening = table.Column<decimal>(type: "TEXT", nullable: false),
                    Sales = table.Column<decimal>(type: "TEXT", nullable: true),
                    Drops = table.Column<decimal>(type: "TEXT", nullable: true),
                    Expected = table.Column<decimal>(type: "TEXT", nullable: true),
                    Actual = table.Column<decimal>(type: "TEXT", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CashDrawerCounts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CashDrawerCounts_CashDrawerSession_CashDrawerSessionId",
                        column: x => x.CashDrawerSessionId,
                        principalTable: "CashDrawerSession",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_CashDrawerCounts_Currencies_CurrencyId",
                        column: x => x.CurrencyId,
                        principalTable: "Currencies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ReceiptCash",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    ReceiptId = table.Column<int>(type: "INTEGER", nullable: false),
                    CurrencyId = table.Column<int>(type: "INTEGER", nullable: false),
                    Received = table.Column<decimal>(type: "TEXT", nullable: false),
                    ChangeGiven = table.Column<decimal>(type: "TEXT", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ReceiptCash", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ReceiptCash_Currencies_CurrencyId",
                        column: x => x.CurrencyId,
                        principalTable: "Currencies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ReceiptCash_Receipts_ReceiptId",
                        column: x => x.ReceiptId,
                        principalTable: "Receipts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CashDrop_CurrencyId",
                table: "CashDrop",
                column: "CurrencyId");

            migrationBuilder.CreateIndex(
                name: "IX_CashDrawerCounts_CashDrawerSessionId_CurrencyId",
                table: "CashDrawerCounts",
                columns: new[] { "CashDrawerSessionId", "CurrencyId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CashDrawerCounts_CurrencyId",
                table: "CashDrawerCounts",
                column: "CurrencyId");

            migrationBuilder.CreateIndex(
                name: "IX_ReceiptCash_CurrencyId",
                table: "ReceiptCash",
                column: "CurrencyId");

            migrationBuilder.CreateIndex(
                name: "IX_ReceiptCash_ReceiptId_CurrencyId",
                table: "ReceiptCash",
                columns: new[] { "ReceiptId", "CurrencyId" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_CashDrop_Currencies_CurrencyId",
                table: "CashDrop",
                column: "CurrencyId",
                principalTable: "Currencies",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_CashDrop_Currencies_CurrencyId",
                table: "CashDrop");

            migrationBuilder.DropTable(
                name: "CashDrawerCounts");

            migrationBuilder.DropTable(
                name: "ReceiptCash");

            migrationBuilder.DropIndex(
                name: "IX_CashDrop_CurrencyId",
                table: "CashDrop");

            migrationBuilder.DropColumn(
                name: "CurrencyAmount",
                table: "CashDrop");

            migrationBuilder.DropColumn(
                name: "CurrencyId",
                table: "CashDrop");
        }
    }
}
