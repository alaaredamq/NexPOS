using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class InvoiceSeries : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "InvoiceNumber",
                table: "Receipts",
                type: "TEXT",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "InvoiceSequence",
                table: "Receipts",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "InvoiceYear",
                table: "Receipts",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "InvoicedAt",
                table: "Receipts",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Receipts_InvoiceNumber",
                table: "Receipts",
                column: "InvoiceNumber",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Receipts_InvoiceYear_InvoiceSequence",
                table: "Receipts",
                columns: new[] { "InvoiceYear", "InvoiceSequence" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Receipts_InvoiceNumber",
                table: "Receipts");

            migrationBuilder.DropIndex(
                name: "IX_Receipts_InvoiceYear_InvoiceSequence",
                table: "Receipts");

            migrationBuilder.DropColumn(
                name: "InvoiceNumber",
                table: "Receipts");

            migrationBuilder.DropColumn(
                name: "InvoiceSequence",
                table: "Receipts");

            migrationBuilder.DropColumn(
                name: "InvoiceYear",
                table: "Receipts");

            migrationBuilder.DropColumn(
                name: "InvoicedAt",
                table: "Receipts");
        }
    }
}
