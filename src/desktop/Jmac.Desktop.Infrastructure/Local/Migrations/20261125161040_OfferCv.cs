using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jmac.Desktop.Infrastructure.Local.Migrations
{
    /// <inheritdoc />
    public partial class OfferCv : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Cv",
                table: "PendingChanges",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CvLabel",
                table: "Offers",
                type: "TEXT",
                maxLength: 220,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Cv",
                table: "PendingChanges");

            migrationBuilder.DropColumn(
                name: "CvLabel",
                table: "Offers");
        }
    }
}
