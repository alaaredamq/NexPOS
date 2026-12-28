using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cloud.Data.MigrationsSqlServer
{
    /// <inheritdoc />
    public partial class AddExpenseClientSqlServer : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ClientId",
                table: "Expenses",
                type: "int",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Expenses_ClientId_SpentOn",
                table: "Expenses",
                columns: new[] { "ClientId", "SpentOn" });

            migrationBuilder.AddForeignKey(
                name: "FK_Expenses_Clients_ClientId",
                table: "Expenses",
                column: "ClientId",
                principalTable: "Clients",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Expenses_Clients_ClientId",
                table: "Expenses");

            migrationBuilder.DropIndex(
                name: "IX_Expenses_ClientId_SpentOn",
                table: "Expenses");

            migrationBuilder.DropColumn(
                name: "ClientId",
                table: "Expenses");
        }
    }
}
