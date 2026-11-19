using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace Jmac.Modules.Offers.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Initial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "offers");

            migrationBuilder.CreateTable(
                name: "ApplicationStages",
                schema: "offers",
                columns: table => new
                {
                    Id = table.Column<byte>(type: "tinyint", nullable: false),
                    Code = table.Column<string>(type: "varchar(40)", unicode: false, maxLength: 40, nullable: false),
                    LabelPl = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                    LabelEn = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                    Icon = table.Column<string>(type: "nvarchar(8)", maxLength: 8, nullable: false),
                    Color = table.Column<string>(type: "varchar(7)", unicode: false, maxLength: 7, nullable: false),
                    SortPriority = table.Column<int>(type: "int", nullable: false),
                    IsActivePipeline = table.Column<bool>(type: "bit", nullable: false),
                    IsTerminal = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ApplicationStages", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Offers",
                schema: "offers",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Source = table.Column<byte>(type: "tinyint", nullable: false),
                    SourceUrl = table.Column<string>(type: "nvarchar(2048)", maxLength: 2048, nullable: true),
                    NormalizedUrl = table.Column<string>(type: "nvarchar(2048)", maxLength: 2048, nullable: true),
                    UrlHash = table.Column<byte[]>(type: "binary(32)", fixedLength: true, maxLength: 32, nullable: true),
                    SourceExternalId = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    ApplyUrl = table.Column<string>(type: "nvarchar(2048)", maxLength: 2048, nullable: true),
                    Title = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: false),
                    Company = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    CompanyKey = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Location = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    WorkMode = table.Column<byte>(type: "tinyint", nullable: false),
                    ContractTypes = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    Seniority = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: true),
                    SalaryMin = table.Column<decimal>(type: "decimal(12,2)", precision: 12, scale: 2, nullable: true),
                    SalaryMax = table.Column<decimal>(type: "decimal(12,2)", precision: 12, scale: 2, nullable: true),
                    SalaryCurrency = table.Column<string>(type: "varchar(3)", unicode: false, maxLength: 3, nullable: true),
                    SalaryPeriod = table.Column<byte>(type: "tinyint", nullable: true),
                    SalaryIsGross = table.Column<bool>(type: "bit", nullable: true),
                    DescriptionText = table.Column<string>(type: "nvarchar(max)", maxLength: 400, nullable: true),
                    DescriptionMarkdown = table.Column<string>(type: "nvarchar(max)", maxLength: 400, nullable: true),
                    StageId = table.Column<byte>(type: "tinyint", nullable: false),
                    AppliedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", precision: 3, nullable: true),
                    CvLanguage = table.Column<string>(type: "varchar(2)", unicode: false, maxLength: 2, nullable: true),
                    SentCvVersionId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ExpiresAt = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", precision: 3, nullable: true),
                    Notes = table.Column<string>(type: "nvarchar(max)", maxLength: 400, nullable: true),
                    Rating = table.Column<byte>(type: "tinyint", nullable: true),
                    DeletedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", precision: 3, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", precision: 3, nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", precision: 3, nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Offers", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Offers_ApplicationStages_StageId",
                        column: x => x.StageId,
                        principalSchema: "offers",
                        principalTable: "ApplicationStages",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Folders",
                schema: "offers",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OfferId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ParentId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Name = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    Kind = table.Column<byte>(type: "tinyint", nullable: false),
                    SortOrder = table.Column<int>(type: "int", nullable: false),
                    DeletedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", precision: 3, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", precision: 3, nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", precision: 3, nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Folders", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Folders_Folders_ParentId",
                        column: x => x.ParentId,
                        principalSchema: "offers",
                        principalTable: "Folders",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_Folders_Offers_OfferId",
                        column: x => x.OfferId,
                        principalSchema: "offers",
                        principalTable: "Offers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "OfferStageHistory",
                schema: "offers",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OfferId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    FromStageId = table.Column<byte>(type: "tinyint", nullable: true),
                    ToStageId = table.Column<byte>(type: "tinyint", nullable: false),
                    ChangedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", precision: 3, nullable: false),
                    Note = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    Source = table.Column<byte>(type: "tinyint", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", precision: 3, nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", precision: 3, nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OfferStageHistory", x => x.Id);
                    table.ForeignKey(
                        name: "FK_OfferStageHistory_Offers_OfferId",
                        column: x => x.OfferId,
                        principalSchema: "offers",
                        principalTable: "Offers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.InsertData(
                schema: "offers",
                table: "ApplicationStages",
                columns: new[] { "Id", "Code", "Color", "Icon", "IsActivePipeline", "IsTerminal", "LabelEn", "LabelPl", "SortPriority" },
                values: new object[,]
                {
                    { (byte)1, "saved", "#64748b", "🔖", false, false, "Saved", "Zapisana", 20 },
                    { (byte)2, "applied", "#2563eb", "📨", false, false, "Applied", "Złożona", 30 },
                    { (byte)3, "hr_contact", "#0891b2", "📞", true, false, "HR contact", "Kontakt HR", 40 },
                    { (byte)4, "recruitment_task", "#7c3aed", "💻", true, false, "Recruitment task", "Zadanie rekrutacyjne", 50 },
                    { (byte)5, "technical_interview", "#c026d3", "🗣️", true, false, "Technical interview", "Rozmowa techniczna", 60 },
                    { (byte)6, "final_stage", "#d97706", "⭐", true, false, "Final stage", "Etap końcowy", 70 },
                    { (byte)7, "job_offer", "#16a34a", "🎉", true, false, "Job offer", "Oferta pracy", 80 },
                    { (byte)8, "rejected", "#dc2626", "✖", false, true, "Rejected", "Odrzucona", 0 },
                    { (byte)9, "withdrawn", "#78716c", "↩", false, true, "Withdrawn", "Rezygnacja", 10 }
                });

            migrationBuilder.CreateIndex(
                name: "IX_ApplicationStages_Code",
                schema: "offers",
                table: "ApplicationStages",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Folders_OfferId_SortOrder",
                schema: "offers",
                table: "Folders",
                columns: new[] { "OfferId", "SortOrder" });

            migrationBuilder.CreateIndex(
                name: "IX_Folders_ParentId",
                schema: "offers",
                table: "Folders",
                column: "ParentId");

            migrationBuilder.CreateIndex(
                name: "IX_Folders_UserId",
                schema: "offers",
                table: "Folders",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_Folders_UserId_RowVersion",
                schema: "offers",
                table: "Folders",
                columns: new[] { "UserId", "RowVersion" });

            migrationBuilder.CreateIndex(
                name: "IX_Offers_StageId",
                schema: "offers",
                table: "Offers",
                column: "StageId");

            migrationBuilder.CreateIndex(
                name: "IX_Offers_UserId",
                schema: "offers",
                table: "Offers",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_Offers_UserId_AppliedAt",
                schema: "offers",
                table: "Offers",
                columns: new[] { "UserId", "AppliedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_Offers_UserId_CompanyKey",
                schema: "offers",
                table: "Offers",
                columns: new[] { "UserId", "CompanyKey" });

            migrationBuilder.CreateIndex(
                name: "IX_Offers_UserId_RowVersion",
                schema: "offers",
                table: "Offers",
                columns: new[] { "UserId", "RowVersion" });

            migrationBuilder.CreateIndex(
                name: "IX_Offers_UserId_StageId_UpdatedAt",
                schema: "offers",
                table: "Offers",
                columns: new[] { "UserId", "StageId", "UpdatedAt" });

            migrationBuilder.CreateIndex(
                name: "UX_Offers_User_Source_ExternalId",
                schema: "offers",
                table: "Offers",
                columns: new[] { "UserId", "Source", "SourceExternalId" },
                unique: true,
                filter: "[DeletedAt] IS NULL AND [SourceExternalId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "UX_Offers_User_UrlHash",
                schema: "offers",
                table: "Offers",
                columns: new[] { "UserId", "UrlHash" },
                unique: true,
                filter: "[DeletedAt] IS NULL AND [UrlHash] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_OfferStageHistory_OfferId_ChangedAt",
                schema: "offers",
                table: "OfferStageHistory",
                columns: new[] { "OfferId", "ChangedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_OfferStageHistory_UserId",
                schema: "offers",
                table: "OfferStageHistory",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_OfferStageHistory_UserId_RowVersion",
                schema: "offers",
                table: "OfferStageHistory",
                columns: new[] { "UserId", "RowVersion" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Folders",
                schema: "offers");

            migrationBuilder.DropTable(
                name: "OfferStageHistory",
                schema: "offers");

            migrationBuilder.DropTable(
                name: "Offers",
                schema: "offers");

            migrationBuilder.DropTable(
                name: "ApplicationStages",
                schema: "offers");
        }
    }
}
