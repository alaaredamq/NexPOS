using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cloud.Data.MigrationsSqlServer
{
    /// <inheritdoc />
    public partial class AddPasswordUnlockedLoginsSqlServer : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "KeyIterations",
                table: "OwnerUsers",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "KeySalt",
                table: "OwnerUsers",
                type: "nvarchar(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "WrappedKey",
                table: "OwnerUsers",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "KeyIterations",
                table: "OwnerUsers");

            migrationBuilder.DropColumn(
                name: "KeySalt",
                table: "OwnerUsers");

            migrationBuilder.DropColumn(
                name: "WrappedKey",
                table: "OwnerUsers");
        }
    }
}
