using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace Jmac.Modules.Offers.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class LocalBaseline : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "offers_ApplicationStages",
                columns: table => new
                {
                    Id = table.Column<byte>(type: "INTEGER", nullable: false),
                    Code = table.Column<string>(type: "TEXT", unicode: false, maxLength: 40, nullable: false),
                    LabelPl = table.Column<string>(type: "TEXT", maxLength: 60, nullable: false),
                    LabelEn = table.Column<string>(type: "TEXT", maxLength: 60, nullable: false),
                    Icon = table.Column<string>(type: "TEXT", maxLength: 8, nullable: false),
                    Color = table.Column<string>(type: "TEXT", unicode: false, maxLength: 7, nullable: false),
                    SortPriority = table.Column<int>(type: "INTEGER", nullable: false),
                    IsActivePipeline = table.Column<bool>(type: "INTEGER", nullable: false),
                    IsTerminal = table.Column<bool>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_offers_ApplicationStages", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "offers_Offers",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    Source = table.Column<byte>(type: "INTEGER", nullable: false),
                    SourceUrl = table.Column<string>(type: "TEXT", maxLength: 2048, nullable: true),
                    NormalizedUrl = table.Column<string>(type: "TEXT", maxLength: 2048, nullable: true),
                    UrlHash = table.Column<byte[]>(type: "BLOB", fixedLength: true, maxLength: 32, nullable: true),
                    SourceExternalId = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    ApplyUrl = table.Column<string>(type: "TEXT", maxLength: 2048, nullable: true),
                    Title = table.Column<string>(type: "TEXT", maxLength: 300, nullable: false),
                    Company = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    CompanyKey = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    Location = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    WorkMode = table.Column<byte>(type: "INTEGER", nullable: false),
                    ContractTypes = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    Seniority = table.Column<string>(type: "TEXT", maxLength: 60, nullable: true),
                    SalaryMin = table.Column<double>(type: "REAL", precision: 12, scale: 2, nullable: true),
                    SalaryMax = table.Column<double>(type: "REAL", precision: 12, scale: 2, nullable: true),
                    SalaryCurrency = table.Column<string>(type: "TEXT", unicode: false, maxLength: 3, nullable: true),
                    SalaryPeriod = table.Column<byte>(type: "INTEGER", nullable: true),
                    SalaryIsGross = table.Column<bool>(type: "INTEGER", nullable: true),
                    DescriptionText = table.Column<string>(type: "TEXT", maxLength: 400, nullable: true),
                    DescriptionMarkdown = table.Column<string>(type: "TEXT", maxLength: 400, nullable: true),
                    StageId = table.Column<byte>(type: "INTEGER", nullable: false),
                    AppliedAt = table.Column<long>(type: "INTEGER", nullable: true),
                    CvLanguage = table.Column<string>(type: "TEXT", unicode: false, maxLength: 2, nullable: true),
                    SentCvVersionId = table.Column<Guid>(type: "TEXT", nullable: true),
                    ExpiresAt = table.Column<long>(type: "INTEGER", nullable: true),
                    Notes = table.Column<string>(type: "TEXT", maxLength: 400, nullable: true),
                    Rating = table.Column<byte>(type: "INTEGER", nullable: true),
                    DeletedAt = table.Column<long>(type: "INTEGER", nullable: true),
                    CreatedAt = table.Column<long>(type: "INTEGER", nullable: false),
                    UpdatedAt = table.Column<long>(type: "INTEGER", nullable: false),
                    RowVersion = table.Column<long>(type: "INTEGER", nullable: false),
                    UserId = table.Column<Guid>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_offers_Offers", x => x.Id);
                    table.ForeignKey(
                        name: "FK_offers_Offers_offers_ApplicationStages_StageId",
                        column: x => x.StageId,
                        principalTable: "offers_ApplicationStages",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "offers_Folders",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    OfferId = table.Column<Guid>(type: "TEXT", nullable: false),
                    ParentId = table.Column<Guid>(type: "TEXT", nullable: true),
                    Name = table.Column<string>(type: "TEXT", maxLength: 120, nullable: false),
                    Kind = table.Column<byte>(type: "INTEGER", nullable: false),
                    SortOrder = table.Column<int>(type: "INTEGER", nullable: false),
                    DeletedAt = table.Column<long>(type: "INTEGER", nullable: true),
                    CreatedAt = table.Column<long>(type: "INTEGER", nullable: false),
                    UpdatedAt = table.Column<long>(type: "INTEGER", nullable: false),
                    RowVersion = table.Column<long>(type: "INTEGER", nullable: false),
                    UserId = table.Column<Guid>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_offers_Folders", x => x.Id);
                    table.ForeignKey(
                        name: "FK_offers_Folders_offers_Folders_ParentId",
                        column: x => x.ParentId,
                        principalTable: "offers_Folders",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_offers_Folders_offers_Offers_OfferId",
                        column: x => x.OfferId,
                        principalTable: "offers_Offers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "offers_OfferReminders",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    OfferId = table.Column<Guid>(type: "TEXT", nullable: false),
                    DueAt = table.Column<long>(type: "INTEGER", nullable: false),
                    Text = table.Column<string>(type: "TEXT", maxLength: 500, nullable: false),
                    Source = table.Column<byte>(type: "INTEGER", nullable: false),
                    DoneAt = table.Column<long>(type: "INTEGER", nullable: true),
                    DeletedAt = table.Column<long>(type: "INTEGER", nullable: true),
                    CreatedAt = table.Column<long>(type: "INTEGER", nullable: false),
                    UpdatedAt = table.Column<long>(type: "INTEGER", nullable: false),
                    RowVersion = table.Column<long>(type: "INTEGER", nullable: false),
                    UserId = table.Column<Guid>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_offers_OfferReminders", x => x.Id);
                    table.ForeignKey(
                        name: "FK_offers_OfferReminders_offers_Offers_OfferId",
                        column: x => x.OfferId,
                        principalTable: "offers_Offers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "offers_OfferStageHistory",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    OfferId = table.Column<Guid>(type: "TEXT", nullable: false),
                    FromStageId = table.Column<byte>(type: "INTEGER", nullable: true),
                    ToStageId = table.Column<byte>(type: "INTEGER", nullable: false),
                    ChangedAt = table.Column<long>(type: "INTEGER", nullable: false),
                    Note = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true),
                    Source = table.Column<byte>(type: "INTEGER", nullable: false),
                    CreatedAt = table.Column<long>(type: "INTEGER", nullable: false),
                    UpdatedAt = table.Column<long>(type: "INTEGER", nullable: false),
                    RowVersion = table.Column<long>(type: "INTEGER", nullable: false),
                    UserId = table.Column<Guid>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_offers_OfferStageHistory", x => x.Id);
                    table.ForeignKey(
                        name: "FK_offers_OfferStageHistory_offers_Offers_OfferId",
                        column: x => x.OfferId,
                        principalTable: "offers_Offers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "offers_Files",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    OfferId = table.Column<Guid>(type: "TEXT", nullable: false),
                    FolderId = table.Column<Guid>(type: "TEXT", nullable: false),
                    FileName = table.Column<string>(type: "TEXT", maxLength: 255, nullable: false),
                    ContentType = table.Column<string>(type: "TEXT", unicode: false, maxLength: 120, nullable: false),
                    SizeBytes = table.Column<long>(type: "INTEGER", nullable: false),
                    Sha256 = table.Column<byte[]>(type: "BLOB", fixedLength: true, maxLength: 32, nullable: false),
                    BlobKey = table.Column<string>(type: "TEXT", unicode: false, maxLength: 300, nullable: false),
                    Status = table.Column<byte>(type: "INTEGER", nullable: false),
                    UploadedAt = table.Column<long>(type: "INTEGER", nullable: true),
                    UploadedFrom = table.Column<byte>(type: "INTEGER", nullable: false),
                    DeletedAt = table.Column<long>(type: "INTEGER", nullable: true),
                    CreatedAt = table.Column<long>(type: "INTEGER", nullable: false),
                    UpdatedAt = table.Column<long>(type: "INTEGER", nullable: false),
                    RowVersion = table.Column<long>(type: "INTEGER", nullable: false),
                    UserId = table.Column<Guid>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_offers_Files", x => x.Id);
                    table.ForeignKey(
                        name: "FK_offers_Files_offers_Folders_FolderId",
                        column: x => x.FolderId,
                        principalTable: "offers_Folders",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_offers_Files_offers_Offers_OfferId",
                        column: x => x.OfferId,
                        principalTable: "offers_Offers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.InsertData(
                table: "offers_ApplicationStages",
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
                name: "IX_offers_ApplicationStages_Code",
                table: "offers_ApplicationStages",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_offers_Files_FolderId",
                table: "offers_Files",
                column: "FolderId");

            migrationBuilder.CreateIndex(
                name: "IX_offers_Files_OfferId_FolderId",
                table: "offers_Files",
                columns: new[] { "OfferId", "FolderId" },
                filter: "\"DeletedAt\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_offers_Files_UserId",
                table: "offers_Files",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_offers_Files_UserId_RowVersion",
                table: "offers_Files",
                columns: new[] { "UserId", "RowVersion" });

            migrationBuilder.CreateIndex(
                name: "IX_offers_Files_UserId_Sha256",
                table: "offers_Files",
                columns: new[] { "UserId", "Sha256" });

            migrationBuilder.CreateIndex(
                name: "IX_offers_Folders_OfferId_SortOrder",
                table: "offers_Folders",
                columns: new[] { "OfferId", "SortOrder" });

            migrationBuilder.CreateIndex(
                name: "IX_offers_Folders_ParentId",
                table: "offers_Folders",
                column: "ParentId");

            migrationBuilder.CreateIndex(
                name: "IX_offers_Folders_UserId",
                table: "offers_Folders",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_offers_Folders_UserId_RowVersion",
                table: "offers_Folders",
                columns: new[] { "UserId", "RowVersion" });

            migrationBuilder.CreateIndex(
                name: "IX_offers_OfferReminders_OfferId_DueAt",
                table: "offers_OfferReminders",
                columns: new[] { "OfferId", "DueAt" },
                filter: "\"DeletedAt\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_offers_OfferReminders_UserId",
                table: "offers_OfferReminders",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_offers_OfferReminders_UserId_DueAt",
                table: "offers_OfferReminders",
                columns: new[] { "UserId", "DueAt" },
                filter: "\"DeletedAt\" IS NULL AND \"DoneAt\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_offers_OfferReminders_UserId_RowVersion",
                table: "offers_OfferReminders",
                columns: new[] { "UserId", "RowVersion" });

            migrationBuilder.CreateIndex(
                name: "IX_offers_Offers_StageId",
                table: "offers_Offers",
                column: "StageId");

            migrationBuilder.CreateIndex(
                name: "IX_offers_Offers_UserId",
                table: "offers_Offers",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_offers_Offers_UserId_AppliedAt",
                table: "offers_Offers",
                columns: new[] { "UserId", "AppliedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_offers_Offers_UserId_CompanyKey",
                table: "offers_Offers",
                columns: new[] { "UserId", "CompanyKey" });

            migrationBuilder.CreateIndex(
                name: "IX_offers_Offers_UserId_RowVersion",
                table: "offers_Offers",
                columns: new[] { "UserId", "RowVersion" });

            migrationBuilder.CreateIndex(
                name: "IX_offers_Offers_UserId_StageId_UpdatedAt",
                table: "offers_Offers",
                columns: new[] { "UserId", "StageId", "UpdatedAt" });

            migrationBuilder.CreateIndex(
                name: "UX_Offers_User_Source_ExternalId",
                table: "offers_Offers",
                columns: new[] { "UserId", "Source", "SourceExternalId" },
                unique: true,
                filter: "\"DeletedAt\" IS NULL AND \"SourceExternalId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "UX_Offers_User_UrlHash",
                table: "offers_Offers",
                columns: new[] { "UserId", "UrlHash" },
                unique: true,
                filter: "\"DeletedAt\" IS NULL AND \"UrlHash\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_offers_OfferStageHistory_OfferId_ChangedAt",
                table: "offers_OfferStageHistory",
                columns: new[] { "OfferId", "ChangedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_offers_OfferStageHistory_UserId",
                table: "offers_OfferStageHistory",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_offers_OfferStageHistory_UserId_RowVersion",
                table: "offers_OfferStageHistory",
                columns: new[] { "UserId", "RowVersion" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "offers_Files");

            migrationBuilder.DropTable(
                name: "offers_OfferReminders");

            migrationBuilder.DropTable(
                name: "offers_OfferStageHistory");

            migrationBuilder.DropTable(
                name: "offers_Folders");

            migrationBuilder.DropTable(
                name: "offers_Offers");

            migrationBuilder.DropTable(
                name: "offers_ApplicationStages");
        }
    }
}
