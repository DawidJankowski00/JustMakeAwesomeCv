using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jmac.Modules.Ai.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class LocalBaseline : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ai_Extractions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    InputHash = table.Column<string>(type: "TEXT", unicode: false, maxLength: 64, nullable: false),
                    Provider = table.Column<string>(type: "TEXT", maxLength: 40, nullable: false),
                    Model = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    PromptVersion = table.Column<string>(type: "TEXT", maxLength: 40, nullable: false),
                    Output = table.Column<string>(type: "TEXT", maxLength: 400, nullable: false),
                    InputTokens = table.Column<int>(type: "INTEGER", nullable: true),
                    OutputTokens = table.Column<int>(type: "INTEGER", nullable: true),
                    DurationMs = table.Column<int>(type: "INTEGER", nullable: false),
                    CreatedAt = table.Column<long>(type: "INTEGER", nullable: false),
                    UpdatedAt = table.Column<long>(type: "INTEGER", nullable: false),
                    RowVersion = table.Column<long>(type: "INTEGER", nullable: false),
                    UserId = table.Column<Guid>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ai_Extractions", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ai_ModelUsageDaily",
                columns: table => new
                {
                    Day = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    Provider = table.Column<string>(type: "TEXT", maxLength: 40, nullable: false),
                    Model = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    Requests = table.Column<int>(type: "INTEGER", nullable: false),
                    Exhausted = table.Column<bool>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ai_ModelUsageDaily", x => new { x.Day, x.Provider, x.Model });
                });

            migrationBuilder.CreateTable(
                name: "ai_Tailorings",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    OfferId = table.Column<Guid>(type: "TEXT", nullable: false),
                    InputHash = table.Column<string>(type: "TEXT", unicode: false, maxLength: 64, nullable: false),
                    Provider = table.Column<string>(type: "TEXT", maxLength: 40, nullable: false),
                    Model = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    PromptVersion = table.Column<string>(type: "TEXT", maxLength: 40, nullable: false),
                    Selection = table.Column<string>(type: "TEXT", maxLength: 400, nullable: false),
                    InputTokens = table.Column<int>(type: "INTEGER", nullable: true),
                    OutputTokens = table.Column<int>(type: "INTEGER", nullable: true),
                    DurationMs = table.Column<int>(type: "INTEGER", nullable: false),
                    CreatedAt = table.Column<long>(type: "INTEGER", nullable: false),
                    UpdatedAt = table.Column<long>(type: "INTEGER", nullable: false),
                    RowVersion = table.Column<long>(type: "INTEGER", nullable: false),
                    UserId = table.Column<Guid>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ai_Tailorings", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ai_UsageDaily",
                columns: table => new
                {
                    UserId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Day = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    Feature = table.Column<string>(type: "TEXT", maxLength: 40, nullable: false),
                    Requests = table.Column<int>(type: "INTEGER", nullable: false),
                    InputTokens = table.Column<long>(type: "INTEGER", nullable: false),
                    OutputTokens = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ai_UsageDaily", x => new { x.UserId, x.Day, x.Feature });
                });

            migrationBuilder.CreateIndex(
                name: "IX_ai_Extractions_UserId",
                table: "ai_Extractions",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_ai_Extractions_UserId_InputHash_PromptVersion_Provider_Model",
                table: "ai_Extractions",
                columns: new[] { "UserId", "InputHash", "PromptVersion", "Provider", "Model" });

            migrationBuilder.CreateIndex(
                name: "IX_ai_Tailorings_UserId",
                table: "ai_Tailorings",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_ai_Tailorings_UserId_OfferId_InputHash_PromptVersion_Provider_Model",
                table: "ai_Tailorings",
                columns: new[] { "UserId", "OfferId", "InputHash", "PromptVersion", "Provider", "Model" });

            migrationBuilder.CreateIndex(
                name: "IX_ai_UsageDaily_UserId",
                table: "ai_UsageDaily",
                column: "UserId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ai_Extractions");

            migrationBuilder.DropTable(
                name: "ai_ModelUsageDaily");

            migrationBuilder.DropTable(
                name: "ai_Tailorings");

            migrationBuilder.DropTable(
                name: "ai_UsageDaily");
        }
    }
}
