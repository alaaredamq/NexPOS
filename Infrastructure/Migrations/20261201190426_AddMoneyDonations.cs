using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddMoneyDonations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "Amount",
                table: "Donations",
                type: "TEXT",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CashDropId",
                table: "Donations",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CurrencyId",
                table: "Donations",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Kind",
                table: "Donations",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "PaidFrom",
                table: "Donations",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "WalletTransactionId",
                table: "Donations",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Donations_CurrencyId",
                table: "Donations",
                column: "CurrencyId");

            migrationBuilder.AddForeignKey(
                name: "FK_Donations_Currencies_CurrencyId",
                table: "Donations",
                column: "CurrencyId",
                principalTable: "Currencies",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Donations_Currencies_CurrencyId",
                table: "Donations");

            migrationBuilder.DropIndex(
                name: "IX_Donations_CurrencyId",
                table: "Donations");

            migrationBuilder.DropColumn(
                name: "Amount",
                table: "Donations");

            migrationBuilder.DropColumn(
                name: "CashDropId",
                table: "Donations");

            migrationBuilder.DropColumn(
                name: "CurrencyId",
                table: "Donations");

            migrationBuilder.DropColumn(
                name: "Kind",
                table: "Donations");

            migrationBuilder.DropColumn(
                name: "PaidFrom",
                table: "Donations");

            migrationBuilder.DropColumn(
                name: "WalletTransactionId",
                table: "Donations");
        }
    }
}
