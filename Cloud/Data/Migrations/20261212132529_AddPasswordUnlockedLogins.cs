using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cloud.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddPasswordUnlockedLogins : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "KeyIterations",
                table: "OwnerUsers",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "KeySalt",
                table: "OwnerUsers",
                type: "TEXT",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "WrappedKey",
                table: "OwnerUsers",
                type: "TEXT",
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
