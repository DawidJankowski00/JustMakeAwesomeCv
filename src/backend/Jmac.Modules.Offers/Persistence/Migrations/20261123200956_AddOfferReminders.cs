using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jmac.Modules.Offers.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddOfferReminders : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "OfferReminders",
                schema: "offers",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OfferId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DueAt = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", precision: 3, nullable: false),
                    Text = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    Source = table.Column<byte>(type: "tinyint", nullable: false),
                    DoneAt = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", precision: 3, nullable: true),
                    DeletedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", precision: 3, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", precision: 3, nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", precision: 3, nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OfferReminders", x => x.Id);
                    table.ForeignKey(
                        name: "FK_OfferReminders_Offers_OfferId",
                        column: x => x.OfferId,
                        principalSchema: "offers",
                        principalTable: "Offers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_OfferReminders_OfferId_DueAt",
                schema: "offers",
                table: "OfferReminders",
                columns: new[] { "OfferId", "DueAt" },
                filter: "[DeletedAt] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_OfferReminders_UserId",
                schema: "offers",
                table: "OfferReminders",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_OfferReminders_UserId_DueAt",
                schema: "offers",
                table: "OfferReminders",
                columns: new[] { "UserId", "DueAt" },
                filter: "[DeletedAt] IS NULL AND [DoneAt] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_OfferReminders_UserId_RowVersion",
                schema: "offers",
                table: "OfferReminders",
                columns: new[] { "UserId", "RowVersion" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "OfferReminders",
                schema: "offers");
        }
    }
}
