using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jmac.Modules.Ai.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class TailoringDrafts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ai_TailoringDrafts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    OfferId = table.Column<Guid>(type: "TEXT", nullable: false),
                    BaseCvId = table.Column<Guid>(type: "TEXT", nullable: true),
                    Language = table.Column<string>(type: "TEXT", unicode: false, maxLength: 2, nullable: false),
                    Source = table.Column<string>(type: "TEXT", maxLength: 40, nullable: false),
                    Selection = table.Column<string>(type: "TEXT", maxLength: 400, nullable: false),
                    CreatedAt = table.Column<long>(type: "INTEGER", nullable: false),
                    UpdatedAt = table.Column<long>(type: "INTEGER", nullable: false),
                    RowVersion = table.Column<long>(type: "INTEGER", nullable: false),
                    UserId = table.Column<Guid>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ai_TailoringDrafts", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ai_TailoringDrafts_UserId",
                table: "ai_TailoringDrafts",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_ai_TailoringDrafts_UserId_OfferId",
                table: "ai_TailoringDrafts",
                columns: new[] { "UserId", "OfferId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ai_TailoringDrafts");
        }
    }
}
