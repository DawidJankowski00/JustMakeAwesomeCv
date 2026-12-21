using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jmac.Modules.Cv.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class VersionStandsFor : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "StandsForVersionNo",
                table: "cv_CvDocumentVersions",
                type: "INTEGER",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "StandsForVersionNo",
                table: "cv_CvDocumentVersions");
        }
    }
}
