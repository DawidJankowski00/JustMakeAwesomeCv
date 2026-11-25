using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jmac.Modules.Cv.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class LocalBaseline : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "cv_CvDocuments",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    Name = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    Language = table.Column<string>(type: "TEXT", unicode: false, maxLength: 2, nullable: false),
                    TemplateId = table.Column<string>(type: "TEXT", unicode: false, maxLength: 50, nullable: false),
                    IsMaster = table.Column<bool>(type: "INTEGER", nullable: false),
                    CurrentVersionId = table.Column<Guid>(type: "TEXT", nullable: true),
                    CurrentVersionNo = table.Column<int>(type: "INTEGER", nullable: false),
                    SourceOfferId = table.Column<Guid>(type: "TEXT", nullable: true),
                    DeletedAt = table.Column<long>(type: "INTEGER", nullable: true),
                    CreatedAt = table.Column<long>(type: "INTEGER", nullable: false),
                    UpdatedAt = table.Column<long>(type: "INTEGER", nullable: false),
                    RowVersion = table.Column<long>(type: "INTEGER", nullable: false),
                    UserId = table.Column<Guid>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_cv_CvDocuments", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "cv_CvDocumentVersions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    CvDocumentId = table.Column<Guid>(type: "TEXT", nullable: false),
                    VersionNo = table.Column<int>(type: "INTEGER", nullable: false),
                    SchemaVersion = table.Column<int>(type: "INTEGER", nullable: false),
                    Content = table.Column<string>(type: "TEXT", maxLength: 400, nullable: false),
                    PdfBlobKey = table.Column<string>(type: "TEXT", maxLength: 300, nullable: true),
                    CreatedBy = table.Column<byte>(type: "INTEGER", nullable: false),
                    ChangeNote = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    CreatedAt = table.Column<long>(type: "INTEGER", nullable: false),
                    UpdatedAt = table.Column<long>(type: "INTEGER", nullable: false),
                    RowVersion = table.Column<long>(type: "INTEGER", nullable: false),
                    UserId = table.Column<Guid>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_cv_CvDocumentVersions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_cv_CvDocumentVersions_cv_CvDocuments_CvDocumentId",
                        column: x => x.CvDocumentId,
                        principalTable: "cv_CvDocuments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_cv_CvDocuments_UserId",
                table: "cv_CvDocuments",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_cv_CvDocuments_UserId_UpdatedAt",
                table: "cv_CvDocuments",
                columns: new[] { "UserId", "UpdatedAt" });

            migrationBuilder.CreateIndex(
                name: "UX_CvDocuments_User_MasterLanguage",
                table: "cv_CvDocuments",
                columns: new[] { "UserId", "Language" },
                unique: true,
                filter: "\"IsMaster\" = 1 AND \"DeletedAt\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_cv_CvDocumentVersions_CvDocumentId_VersionNo",
                table: "cv_CvDocumentVersions",
                columns: new[] { "CvDocumentId", "VersionNo" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_cv_CvDocumentVersions_UserId",
                table: "cv_CvDocumentVersions",
                column: "UserId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "cv_CvDocumentVersions");

            migrationBuilder.DropTable(
                name: "cv_CvDocuments");
        }
    }
}
