using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jmac.Modules.Profile.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ProfileProposals : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "profile_Proposals",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    Kind = table.Column<byte>(type: "INTEGER", nullable: false),
                    Status = table.Column<byte>(type: "INTEGER", nullable: false),
                    Match = table.Column<byte>(type: "INTEGER", nullable: false),
                    MatchedEntryId = table.Column<Guid>(type: "TEXT", nullable: true),
                    MatchedEntryName = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    SavedEntryId = table.Column<Guid>(type: "TEXT", nullable: true),
                    SourceKind = table.Column<string>(type: "TEXT", unicode: false, maxLength: 40, nullable: false),
                    SourceLabel = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    SourceUrl = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    Title = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    Evidence = table.Column<string>(type: "TEXT", maxLength: 2000, nullable: false),
                    PayloadJson = table.Column<string>(type: "TEXT", maxLength: 400, nullable: false),
                    WarningsJson = table.Column<string>(type: "TEXT", maxLength: 400, nullable: true),
                    DedupKey = table.Column<string>(type: "TEXT", maxLength: 250, nullable: false),
                    ResolvedAt = table.Column<long>(type: "INTEGER", nullable: true),
                    CreatedAt = table.Column<long>(type: "INTEGER", nullable: false),
                    UpdatedAt = table.Column<long>(type: "INTEGER", nullable: false),
                    RowVersion = table.Column<long>(type: "INTEGER", nullable: false),
                    UserId = table.Column<Guid>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_profile_Proposals", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "profile_ProposalSettings",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    AutoSaveNew = table.Column<bool>(type: "INTEGER", nullable: false),
                    GitHubAccount = table.Column<string>(type: "TEXT", unicode: false, maxLength: 40, nullable: true),
                    CreatedAt = table.Column<long>(type: "INTEGER", nullable: false),
                    UpdatedAt = table.Column<long>(type: "INTEGER", nullable: false),
                    RowVersion = table.Column<long>(type: "INTEGER", nullable: false),
                    UserId = table.Column<Guid>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_profile_ProposalSettings", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_profile_Proposals_UserId",
                table: "profile_Proposals",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_profile_Proposals_UserId_Status_CreatedAt",
                table: "profile_Proposals",
                columns: new[] { "UserId", "Status", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_profile_Proposals_UserId_Status_DedupKey",
                table: "profile_Proposals",
                columns: new[] { "UserId", "Status", "DedupKey" });

            migrationBuilder.CreateIndex(
                name: "IX_profile_ProposalSettings_UserId",
                table: "profile_ProposalSettings",
                column: "UserId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "profile_Proposals");

            migrationBuilder.DropTable(
                name: "profile_ProposalSettings");
        }
    }
}
