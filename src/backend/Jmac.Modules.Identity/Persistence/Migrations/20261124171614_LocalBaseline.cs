using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jmac.Modules.Identity.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class LocalBaseline : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "users_Users",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    ExternalSubjectId = table.Column<string>(type: "TEXT", maxLength: 128, nullable: false),
                    Email = table.Column<string>(type: "TEXT", maxLength: 320, nullable: true),
                    DisplayName = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    PreferredLanguage = table.Column<string>(type: "TEXT", unicode: false, maxLength: 2, nullable: false),
                    AiDailyRequestQuota = table.Column<int>(type: "INTEGER", nullable: false),
                    LastSeenAt = table.Column<long>(type: "INTEGER", nullable: false),
                    CreatedAt = table.Column<long>(type: "INTEGER", nullable: false),
                    UpdatedAt = table.Column<long>(type: "INTEGER", nullable: false),
                    RowVersion = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_users_Users", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "users_UserSettings",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    DefaultCvLanguage = table.Column<string>(type: "TEXT", unicode: false, maxLength: 2, nullable: false),
                    DefaultTemplate = table.Column<string>(type: "TEXT", unicode: false, maxLength: 50, nullable: false),
                    Theme = table.Column<byte>(type: "INTEGER", nullable: false),
                    FolderTemplateJson = table.Column<string>(type: "TEXT", maxLength: 2000, nullable: false),
                    CreatedAt = table.Column<long>(type: "INTEGER", nullable: false),
                    UpdatedAt = table.Column<long>(type: "INTEGER", nullable: false),
                    RowVersion = table.Column<long>(type: "INTEGER", nullable: false),
                    UserId = table.Column<Guid>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_users_UserSettings", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_users_Users_ExternalSubjectId",
                table: "users_Users",
                column: "ExternalSubjectId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_users_UserSettings_UserId",
                table: "users_UserSettings",
                column: "UserId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "users_Users");

            migrationBuilder.DropTable(
                name: "users_UserSettings");
        }
    }
}
