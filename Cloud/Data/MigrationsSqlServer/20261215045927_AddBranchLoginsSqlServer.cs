using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cloud.Data.MigrationsSqlServer
{
    /// <inheritdoc />
    public partial class AddBranchLoginsSqlServer : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "BranchNumber",
                table: "Sites",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<bool>(
                name: "IsAdmin",
                table: "OwnerUsers",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<Guid>(
                name: "SiteId",
                table: "OwnerUsers",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "LastBranchNumber",
                table: "Clients",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateTable(
                name: "OwnerBranchKeys",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    OwnerUserId = table.Column<int>(type: "int", nullable: false),
                    SiteId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    WrappedKey = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OwnerBranchKeys", x => x.Id);
                    table.ForeignKey(
                        name: "FK_OwnerBranchKeys_OwnerUsers_OwnerUserId",
                        column: x => x.OwnerUserId,
                        principalTable: "OwnerUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_OwnerBranchKeys_Sites_SiteId",
                        column: x => x.SiteId,
                        principalTable: "Sites",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_OwnerUsers_SiteId",
                table: "OwnerUsers",
                column: "SiteId");

            migrationBuilder.CreateIndex(
                name: "IX_OwnerBranchKeys_OwnerUserId_SiteId",
                table: "OwnerBranchKeys",
                columns: new[] { "OwnerUserId", "SiteId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_OwnerBranchKeys_SiteId",
                table: "OwnerBranchKeys",
                column: "SiteId");

            migrationBuilder.AddForeignKey(
                name: "FK_OwnerUsers_Sites_SiteId",
                table: "OwnerUsers",
                column: "SiteId",
                principalTable: "Sites",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            // Each client's branches are numbered in the order they were added (1, 2, 3...): the number gives a branch its code in receipt and
            // invoice numbers. Existing logins stay with the branch they open today (the client's oldest enabled one): nobody becomes an
            // admin, and nobody reaches a second branch, by accident.
            migrationBuilder.Sql(@"UPDATE Sites SET BranchNumber = (SELECT COUNT(*) FROM Sites s2 WHERE s2.ClientId = Sites.ClientId
                AND (s2.CreatedAt < Sites.CreatedAt OR (s2.CreatedAt = Sites.CreatedAt AND s2.Id <= Sites.Id)))");
            migrationBuilder.Sql(@"UPDATE Clients SET LastBranchNumber = COALESCE((SELECT MAX(s.BranchNumber) FROM Sites s WHERE s.ClientId = Clients.Id), 0)");
            migrationBuilder.Sql(@"UPDATE OwnerUsers SET SiteId = (SELECT TOP 1 s.Id FROM Sites s WHERE s.ClientId = OwnerUsers.ClientId
                ORDER BY s.IsDisabled, s.CreatedAt)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_OwnerUsers_Sites_SiteId",
                table: "OwnerUsers");

            migrationBuilder.DropTable(
                name: "OwnerBranchKeys");

            migrationBuilder.DropIndex(
                name: "IX_OwnerUsers_SiteId",
                table: "OwnerUsers");

            migrationBuilder.DropColumn(
                name: "BranchNumber",
                table: "Sites");

            migrationBuilder.DropColumn(
                name: "IsAdmin",
                table: "OwnerUsers");

            migrationBuilder.DropColumn(
                name: "SiteId",
                table: "OwnerUsers");

            migrationBuilder.DropColumn(
                name: "LastBranchNumber",
                table: "Clients");
        }
    }
}
