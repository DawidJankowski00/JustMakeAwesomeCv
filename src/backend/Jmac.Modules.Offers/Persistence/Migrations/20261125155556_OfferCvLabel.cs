using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jmac.Modules.Offers.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class OfferCvLabel : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "SentCvLabel",
                table: "offers_Offers",
                type: "TEXT",
                maxLength: 220,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "SentCvLabel",
                table: "offers_Offers");
        }
    }
}
