using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jmac.Modules.Ai.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Initial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "ai");

            migrationBuilder.CreateTable(
                name: "Extractions",
                schema: "ai",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    InputHash = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                    Provider = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    Model = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    PromptVersion = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    Output = table.Column<string>(type: "nvarchar(max)", maxLength: 400, nullable: false),
                    InputTokens = table.Column<int>(type: "int", nullable: true),
                    OutputTokens = table.Column<int>(type: "int", nullable: true),
                    DurationMs = table.Column<int>(type: "int", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", precision: 3, nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", precision: 3, nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Extractions", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ModelUsageDaily",
                schema: "ai",
                columns: table => new
                {
                    Day = table.Column<DateOnly>(type: "date", nullable: false),
                    Provider = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    Model = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Requests = table.Column<int>(type: "int", nullable: false),
                    Exhausted = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ModelUsageDaily", x => new { x.Day, x.Provider, x.Model });
                });

            migrationBuilder.CreateTable(
                name: "UsageDaily",
                schema: "ai",
                columns: table => new
                {
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Day = table.Column<DateOnly>(type: "date", nullable: false),
                    Feature = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    Requests = table.Column<int>(type: "int", nullable: false),
                    InputTokens = table.Column<long>(type: "bigint", nullable: false),
                    OutputTokens = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_UsageDaily", x => new { x.UserId, x.Day, x.Feature });
                });

            migrationBuilder.CreateIndex(
                name: "IX_Extractions_UserId",
                schema: "ai",
                table: "Extractions",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_Extractions_UserId_InputHash_PromptVersion_Provider_Model",
                schema: "ai",
                table: "Extractions",
                columns: new[] { "UserId", "InputHash", "PromptVersion", "Provider", "Model" });

            migrationBuilder.CreateIndex(
                name: "IX_UsageDaily_UserId",
                schema: "ai",
                table: "UsageDaily",
                column: "UserId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Extractions",
                schema: "ai");

            migrationBuilder.DropTable(
                name: "ModelUsageDaily",
                schema: "ai");

            migrationBuilder.DropTable(
                name: "UsageDaily",
                schema: "ai");
        }
    }
}
