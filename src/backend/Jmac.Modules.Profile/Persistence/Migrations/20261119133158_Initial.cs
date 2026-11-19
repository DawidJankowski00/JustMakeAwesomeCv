using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace Jmac.Modules.Profile.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Initial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "profile");

            migrationBuilder.CreateTable(
                name: "Certifications",
                schema: "profile",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: false),
                    Issuer = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    Date = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: true),
                    CredentialUrl = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    ExpiresAt = table.Column<DateOnly>(type: "date", nullable: true),
                    SortOrder = table.Column<int>(type: "int", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", precision: 3, nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", precision: 3, nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Certifications", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Educations",
                schema: "profile",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Degree = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: false),
                    School = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                    Start = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: true),
                    End = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: true),
                    Location = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: true),
                    Description = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    SortOrder = table.Column<int>(type: "int", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", precision: 3, nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", precision: 3, nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Educations", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Experiences",
                schema: "profile",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Role = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Company = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: false),
                    Location = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: true),
                    Start = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: true),
                    End = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: true),
                    StartDate = table.Column<DateOnly>(type: "date", nullable: true),
                    EndDate = table.Column<DateOnly>(type: "date", nullable: true),
                    Summary = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    Tech = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    SortOrder = table.Column<int>(type: "int", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", precision: 3, nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", precision: 3, nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Experiences", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Languages",
                schema: "profile",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Level = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: true),
                    SortOrder = table.Column<int>(type: "int", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", precision: 3, nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", precision: 3, nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Languages", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Projects",
                schema: "profile",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Link = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    DescriptionPl = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    DescriptionEn = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    Tech = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    IsPublic = table.Column<bool>(type: "bit", nullable: false),
                    SortOrder = table.Column<int>(type: "int", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", precision: 3, nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", precision: 3, nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Projects", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Skills",
                schema: "profile",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Slug = table.Column<string>(type: "varchar(100)", unicode: false, maxLength: 100, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Category = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: false),
                    IsApproved = table.Column<bool>(type: "bit", nullable: false),
                    CreatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Skills", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ExperienceBullets",
                schema: "profile",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ExperienceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TextPl = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    TextEn = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    SortOrder = table.Column<int>(type: "int", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", precision: 3, nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", precision: 3, nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExperienceBullets", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ExperienceBullets_Experiences_ExperienceId",
                        column: x => x.ExperienceId,
                        principalSchema: "profile",
                        principalTable: "Experiences",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ProjectElements",
                schema: "profile",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TextPl = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    TextEn = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    Kind = table.Column<byte>(type: "tinyint", nullable: false),
                    SortOrder = table.Column<int>(type: "int", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", precision: 3, nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", precision: 3, nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProjectElements", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ProjectElements_Projects_ProjectId",
                        column: x => x.ProjectId,
                        principalSchema: "profile",
                        principalTable: "Projects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "SkillAliases",
                schema: "profile",
                columns: table => new
                {
                    Alias = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    SkillId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SkillAliases", x => x.Alias);
                    table.ForeignKey(
                        name: "FK_SkillAliases_Skills_SkillId",
                        column: x => x.SkillId,
                        principalSchema: "profile",
                        principalTable: "Skills",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "UserSkills",
                schema: "profile",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SkillId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Level = table.Column<byte>(type: "tinyint", nullable: true),
                    YearsOfExperience = table.Column<decimal>(type: "decimal(4,1)", precision: 4, scale: 1, nullable: true),
                    LastUsedYear = table.Column<short>(type: "smallint", nullable: true),
                    IsHighlighted = table.Column<bool>(type: "bit", nullable: false),
                    Note = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", precision: 3, nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", precision: 3, nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_UserSkills", x => x.Id);
                    table.ForeignKey(
                        name: "FK_UserSkills_Skills_SkillId",
                        column: x => x.SkillId,
                        principalSchema: "profile",
                        principalTable: "Skills",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.InsertData(
                schema: "profile",
                table: "Skills",
                columns: new[] { "Id", "Category", "CreatedByUserId", "IsApproved", "Name", "Slug" },
                values: new object[,]
                {
                    { new Guid("02c12daa-9c3e-541e-843d-4e2a128f5368"), "frontend", null, true, "Tailwind CSS", "tailwind-css" },
                    { new Guid("02db1090-6eb5-549b-9f2c-dd3d7862a844"), "tools", null, true, "Valgrind", "valgrind" },
                    { new Guid("02ec1301-567d-5410-bf36-c283980d62e2"), "backend", null, true, "Boost", "boost" },
                    { new Guid("046826a2-260b-59cd-b788-5b4a72489a68"), "testing", null, true, "Karma", "karma" },
                    { new Guid("04dc74a8-ded8-5bea-ba80-a53b24fc3591"), "backend", null, true, "Express", "express" },
                    { new Guid("0599ca5f-e47e-5da9-85b3-fb487e8abe85"), "lang", null, true, "Go", "go" },
                    { new Guid("05d05251-da39-5e1f-89ca-0b31073eccbf"), "backend", null, true, "Django REST Framework", "django-rest-framework" },
                    { new Guid("06c7fb57-5acd-50af-8667-f06d52751f61"), "testing", null, true, "Mockito", "mockito" },
                    { new Guid("07152c54-8b3e-5650-8a8d-f333d99d524f"), "devops", null, true, "Helm", "helm" },
                    { new Guid("0763f02c-77fa-5fa1-af1f-9a14367f79a7"), "testing", null, true, "Cypress", "cypress" },
                    { new Guid("079f890d-6170-5c94-bba7-74ea59a5246a"), "devops", null, true, "Azure", "azure" },
                    { new Guid("092827ca-063b-5b33-819d-74f22aec7f70"), "frontend", null, true, "Nuxt", "nuxt" },
                    { new Guid("0c6ccf25-7f0f-5822-8516-2bf03f609d40"), "testing", null, true, "Supertest", "supertest" },
                    { new Guid("0c6ce65c-06a3-5965-aed1-f632cd8375d3"), "tools", null, true, "Grafana", "grafana" },
                    { new Guid("0ca2b28a-f5d5-58ce-b2fd-4e6e02eec48e"), "devops", null, true, "Terraform", "terraform" },
                    { new Guid("0e5b59e7-3ca0-514f-bcea-d51b5e3a039d"), "frontend", null, true, "Inertia.js", "inertiajs" },
                    { new Guid("11c77619-063d-507e-b71e-d2d5d362d418"), "messaging", null, true, "Apache Kafka", "apache-kafka" },
                    { new Guid("122445b3-dc19-5326-8959-4fccd8f9ac0f"), "frontend", null, true, "SCSS", "scss" },
                    { new Guid("16e4eda5-cffa-56e0-9d21-b501283beebc"), "testing", null, true, "REST Assured", "rest-assured" },
                    { new Guid("17101615-2c1b-5022-a272-5d70167e11f7"), "testing", null, true, "Factory Boy", "factory-boy" },
                    { new Guid("1c7f44f0-7e8f-51a3-9dd2-fea0d83fc0ef"), "testing", null, true, "Jasmine", "jasmine" },
                    { new Guid("1d010dae-f4e4-597b-ad1e-57be7d1e2822"), "backend", null, true, "Spring Boot", "spring-boot" },
                    { new Guid("1db52fcf-a58d-5b22-85f6-d07768bb338a"), "backend", null, true, "AutoMapper", "automapper" },
                    { new Guid("20435495-2d9e-5c8b-b382-2c12dc71b19b"), "backend", null, true, "Ruby on Rails", "ruby-on-rails" },
                    { new Guid("2200b527-46fb-5cc3-ba2b-460ffb64f5cc"), "tools", null, true, "Jira", "jira" },
                    { new Guid("28760467-885f-507d-8ed2-1f363522a73e"), "devops", null, true, "Jenkins", "jenkins" },
                    { new Guid("29a930ab-2ce1-5300-8c7e-038ad49cf5d9"), "frontend", null, true, "Next.js", "nextjs" },
                    { new Guid("2a85c583-8cf6-59e1-bab1-0f77012f2de9"), "testing", null, true, "RSpec", "rspec" },
                    { new Guid("2bcac45d-f71f-5668-8481-fc2c49929d22"), "backend", null, true, "Spring Security", "spring-security" },
                    { new Guid("2c4185a6-0dee-5324-a53e-d5eaa0951038"), "frontend", null, true, "Angular", "angular" },
                    { new Guid("2c6cfd12-6d37-5e60-b8ea-a710771035a5"), "frontend", null, true, "HTML5", "html5" },
                    { new Guid("2c821201-ebdd-5ad5-b4cd-fbe62b40861b"), "mobile", null, true, "MVVM", "mvvm" },
                    { new Guid("2d13f296-c1ab-5a93-8e43-3cf1b018ead4"), "lang", null, true, "JavaScript", "javascript" },
                    { new Guid("2dddf268-27f6-5d1d-b6e8-013509b6531d"), "testing", null, true, "Capybara", "capybara" },
                    { new Guid("32c37299-bd3d-5387-9a63-5ee4b5f52737"), "backend", null, true, "GORM", "gorm" },
                    { new Guid("33641336-db7b-59e0-955c-64452cef4847"), "ml", null, true, "pandas", "pandas" },
                    { new Guid("357f293f-ec2e-54df-9b44-59ce2aabdd02"), "data", null, true, "MS SQL Server", "ms-sql-server" },
                    { new Guid("3918f29c-f1a3-5595-b200-857d5df953b9"), "backend", null, true, "Uvicorn", "uvicorn" },
                    { new Guid("39667e3c-bc88-510c-86b5-6ba34842de23"), "frontend", null, true, "Razor", "razor" },
                    { new Guid("3a2c398e-5261-59eb-8488-b8ff2591e809"), "backend", null, true, "ASP.NET Core", "aspnet-core" },
                    { new Guid("3a5708bb-e3e7-55d0-b5e6-e3ec02a8fdcd"), "frontend", null, true, "Blazor", "blazor" },
                    { new Guid("3a88f3dd-9d46-59ea-bc21-7fbc0b83190f"), "devops", null, true, "GitHub Actions", "github-actions" },
                    { new Guid("3c221788-79c2-5823-82cb-0cc92908cfea"), "messaging", null, true, "NATS", "nats" },
                    { new Guid("3c3b29bc-17ad-57f0-92bd-ee6207ee36e0"), "lang", null, true, "SQL", "sql" },
                    { new Guid("3cf24880-a4cc-5d5d-aeb6-8da414d5499b"), "backend", null, true, "CMake", "cmake" },
                    { new Guid("3d45f2c5-6291-53ff-a613-655de15b88d3"), "lang", null, true, "Scala", "scala" },
                    { new Guid("3dc7cc63-d25c-57a7-9658-d98667c5614b"), "backend", null, true, "Livewire", "livewire" },
                    { new Guid("410b21c2-95a0-5274-a9ae-c9cab11922b4"), "backend", null, true, "Composer", "composer" },
                    { new Guid("4120bb7b-8bd1-527c-8709-8301e87227fa"), "data", null, true, "PostgreSQL", "postgresql" },
                    { new Guid("4280472e-983a-599a-916c-c758ba077235"), "tools", null, true, "Fastlane", "fastlane" },
                    { new Guid("43ac1c0a-730f-5156-9bb2-11b664448f0e"), "devops", null, true, "AWS", "aws" },
                    { new Guid("485a297e-5a01-5b73-b282-935a569a2b79"), "testing", null, true, "bUnit", "bunit" },
                    { new Guid("4ce47af5-8c17-59a4-b705-c534de6648ba"), "lang", null, true, "Ruby", "ruby" },
                    { new Guid("4d5957d5-a39c-5c03-a13e-7941c1912a40"), "backend", null, true, "Qt", "qt" },
                    { new Guid("5137b32c-fd19-5834-b729-ef0d6a88ca22"), "backend", null, true, "Sidekiq", "sidekiq" },
                    { new Guid("51cdd4d2-b7b0-5caf-abe5-a54138e8e7ae"), "backend", null, true, "Echo", "echo" },
                    { new Guid("5243ab9b-9572-5d1e-986a-883215b3f997"), "lang", null, true, "C", "c" },
                    { new Guid("52cffa3b-5b94-5597-8f0b-8cf1c3223cd8"), "testing", null, true, "JUnit 5", "junit-5" },
                    { new Guid("539c76ba-1ec9-511a-9216-50e1c30b331a"), "testing", null, true, "Kotest", "kotest" },
                    { new Guid("5449a2be-f016-5baa-b1f4-10335c93c78c"), "backend", null, true, "asyncio", "asyncio" },
                    { new Guid("54983b42-94d6-5b33-a8b8-b955e2814bd4"), "ml", null, true, "Databricks", "databricks" },
                    { new Guid("5569b7e5-04e6-5abe-a1c8-067f2e4b57e7"), "backend", null, true, "Doctrine ORM", "doctrine-orm" },
                    { new Guid("562d8017-9390-537a-bcf5-26cd9f5f719b"), "devops", null, true, "Nginx", "nginx" },
                    { new Guid("58b47c6f-1bed-5903-82cb-d6002fcddae2"), "testing", null, true, "XCTest", "xctest" },
                    { new Guid("596f6476-f7c6-5898-b490-427528780d7e"), "ml", null, true, "Airflow", "airflow" },
                    { new Guid("5a28b230-35a1-582e-85a6-fe43c98414aa"), "mobile", null, true, "Riverpod", "riverpod" },
                    { new Guid("5ae5e705-9e3c-50b9-9bde-67145cfc9507"), "backend", null, true, "STL", "stl" },
                    { new Guid("5b6bab69-ba7f-5989-9e34-3b8980f7e43e"), "backend", null, true, "Protobuf", "protobuf" },
                    { new Guid("5b911655-194c-56a7-a4fd-bffa11e211bd"), "backend", null, true, "Maven", "maven" },
                    { new Guid("5c5e1522-32c7-5b17-afb9-74aceb805350"), "testing", null, true, "Pest", "pest" },
                    { new Guid("5c790de6-8daf-59ed-a62e-231d512e6de8"), "ml", null, true, "dbt", "dbt" },
                    { new Guid("5d667d79-76cd-5334-b010-ac8fd1c5eec8"), "tools", null, true, "Clippy", "clippy" },
                    { new Guid("609732c5-0205-5856-ab9b-3908fbb0b20a"), "lang", null, true, "Swift", "swift" },
                    { new Guid("609f7682-7927-5013-ad05-fb56ed264aa6"), "frontend", null, true, "React", "react" },
                    { new Guid("63e0eb81-0463-5e8e-9972-76a97da7b2b3"), "lang", null, true, "C++17/20", "cpp17-20" },
                    { new Guid("644430d6-cc0a-5bbd-a87e-98534e91b05e"), "mobile", null, true, "React Navigation", "react-navigation" },
                    { new Guid("653237a2-cac2-5c2f-883e-f10a983389ab"), "backend", null, true, "Coroutines", "coroutines" },
                    { new Guid("660a83e3-673c-5325-8088-53aa93f491ec"), "backend", null, true, "Celery", "celery" },
                    { new Guid("66dfa582-5bf3-5aba-9f27-224848e65ec1"), "backend", null, true, "gRPC", "grpc" },
                    { new Guid("6789db9a-9e89-5170-8e38-3261ae06efaa"), "lang", null, true, "Java", "java" },
                    { new Guid("67d6247d-467d-5617-a64e-f686b69bb219"), "backend", null, true, "Django", "django" },
                    { new Guid("68da1267-af82-5800-9f85-535b7dc0a598"), "messaging", null, true, "RabbitMQ", "rabbitmq" },
                    { new Guid("68f563ef-9dd6-5d3f-9d1f-64d9e3751136"), "tools", null, true, "GDB", "gdb" },
                    { new Guid("6cb478b7-2f65-5a8d-ab86-61b34166a2b1"), "testing", null, true, "React Testing Library", "react-testing-library" },
                    { new Guid("6e25c766-8b1f-57b5-8d9a-30d8b5d7e0eb"), "backend", null, true, "Firebase", "firebase" },
                    { new Guid("6fd6d26b-81ce-5aa8-a33c-a908b3289b98"), "frontend", null, true, "CSS3", "css3" },
                    { new Guid("70a0432d-6a0c-5cc8-8d51-253744571a5f"), "data", null, true, "Redis", "redis" },
                    { new Guid("70deee7f-6842-5a00-bf5e-43b02d7a881f"), "backend", null, true, "MediatR", "mediatr" },
                    { new Guid("70ef57bc-8e1c-589a-bad9-0110150819ca"), "devops", null, true, "Ansible", "ansible" },
                    { new Guid("71ac4142-2391-5a4e-bcb9-3dd356587b94"), "mobile", null, true, "Flow", "flow" },
                    { new Guid("71e9d64d-ba3b-5fa3-bda1-205fad95c7e3"), "backend", null, true, "Twig", "twig" },
                    { new Guid("72e6b58a-eb53-53a9-af74-adfce3c8fafe"), "backend", null, true, "Node.js", "nodejs" },
                    { new Guid("75e0b52c-b23c-5934-8214-292f62a10710"), "frontend", null, true, "Vue.js", "vuejs" },
                    { new Guid("773e0f04-4206-5673-9116-627f66771036"), "frontend", null, true, "TanStack Query", "tanstack-query" },
                    { new Guid("779b3926-cef6-500e-943c-9fb5d8c10114"), "testing", null, true, "PHPUnit", "phpunit" },
                    { new Guid("792d6a2e-2c2d-5620-a538-c1559f235bc7"), "frontend", null, true, "Vite", "vite" },
                    { new Guid("7956e4b0-84e3-567a-b0e0-dccdcf915324"), "tools", null, true, "Xcode", "xcode" },
                    { new Guid("7aa1cefb-010c-58fe-bbe1-4f756c2425af"), "devops", null, true, "AWS SageMaker", "aws-sagemaker" },
                    { new Guid("7b26c702-9edf-5862-9e80-c03ff987659f"), "mobile", null, true, "Expo", "expo" },
                    { new Guid("7cae99d9-cdf7-536e-9767-2d53ec497b83"), "backend", null, true, "Ktor", "ktor" },
                    { new Guid("7dcf9031-ca8b-5138-b056-4b9d6c818f48"), "lang", null, true, "Kotlin", "kotlin" },
                    { new Guid("7ea7e62e-21b6-5281-9d2c-0ec6556d9754"), "testing", null, true, "Playwright", "playwright" },
                    { new Guid("80bf45ad-f63d-5575-9dd2-00873ce7c4c8"), "frontend", null, true, "MudBlazor", "mudblazor" },
                    { new Guid("81186318-e086-59c8-9ca0-30ea42144d35"), "mobile", null, true, "Room", "room" },
                    { new Guid("82e0018e-aba6-57a2-b552-7d289928217c"), "testing", null, true, "httpx", "httpx" },
                    { new Guid("83bad292-4fe9-50d0-a8fa-e0c30cb8e5c9"), "testing", null, true, "Jest", "jest" },
                    { new Guid("85f0dcb3-c74f-5207-aaed-00307f60c922"), "data", null, true, "MongoDB", "mongodb" },
                    { new Guid("864de768-bb9b-5437-9617-c02bcb44afb7"), "devops", null, true, "Argo CD", "argo-cd" },
                    { new Guid("8af15576-9d21-5e33-b230-a9312dee9c5a"), "backend", null, true, "Laravel", "laravel" },
                    { new Guid("8c1510cc-9125-56a6-9a21-98a008e1bc85"), "tools", null, true, "Linux", "linux" },
                    { new Guid("8c57e16b-e0e9-5dc1-bf03-f34652869de6"), "testing", null, true, "Detox", "detox" },
                    { new Guid("8c5c1607-0c80-5213-b9bb-8d52a87aae9c"), "tools", null, true, "ELK Stack", "elk-stack" },
                    { new Guid("8c9d22a1-338c-5ba7-be77-770e3785ab7a"), "tools", null, true, "Android Studio", "android-studio" },
                    { new Guid("8d2385a7-a780-5054-ba4a-80094ec87735"), "tools", null, true, "Storybook", "storybook" },
                    { new Guid("92257b8e-3176-57ac-b124-cd9e63085031"), "messaging", null, true, "Azure Service Bus", "azure-service-bus" },
                    { new Guid("928070b7-7c19-54b8-b6a7-c88fbee89cb7"), "tools", null, true, "Figma", "figma" },
                    { new Guid("9350e948-745f-58ea-8bdb-9b3a3f154caf"), "backend", null, true, "SignalR", "signalr" },
                    { new Guid("94c517cf-7833-5fb0-bb4b-a31e780a4762"), "backend", null, true, "GraphQL", "graphql" },
                    { new Guid("94f19ce7-ec73-5fac-9a1e-4a3288201277"), "tools", null, true, "Nx", "nx" },
                    { new Guid("9677b008-1fc8-584a-8d5a-37d05735bbee"), "testing", null, true, "xUnit", "xunit" },
                    { new Guid("98ae6913-42e4-51c2-a59e-a00caae7a12a"), "testing", null, true, "Testcontainers", "testcontainers" },
                    { new Guid("99692263-021a-5b98-addf-90d3875b9585"), "backend", null, true, "Tokio", "tokio" },
                    { new Guid("99b82147-9052-51a5-a5ec-04f5d9d2d64f"), "lang", null, true, "Dart", "dart" },
                    { new Guid("99cc89c4-d94e-512b-8fd1-e8b476d5c5e8"), "backend", null, true, "Gin", "gin" },
                    { new Guid("9a0e682f-f9ba-53c5-851b-5ef1be94fdc7"), "frontend", null, true, "Vue 3", "vue-3" },
                    { new Guid("9ddbdfba-dadf-5138-956c-5362998a2e01"), "testing", null, true, "Selenium WebDriver", "selenium-webdriver" },
                    { new Guid("a1f78f93-0fa2-5ca4-aadf-96054b835c5f"), "testing", null, true, "Vitest", "vitest" },
                    { new Guid("a2ff1512-04f3-5b60-b88b-bdb229a2f1e2"), "devops", null, true, "GitLab CI", "gitlab-ci" },
                    { new Guid("a69324c9-d431-5727-a434-50ccb2ddffb1"), "backend", null, true, "Gunicorn", "gunicorn" },
                    { new Guid("a6bed04c-278d-53d4-97c1-79ce73ace33e"), "data", null, true, "Oracle", "oracle" },
                    { new Guid("aa9c36f7-bcc2-5721-9ec0-c9c628eb4bd1"), "testing", null, true, "NUnit", "nunit" },
                    { new Guid("aaa324f5-540e-5a25-871d-03c341ebb1f7"), "ml", null, true, "Apache Spark", "apache-spark" },
                    { new Guid("ab0eef20-2b46-5bf8-aef1-5ad8e365c0ff"), "data", null, true, "Snowflake", "snowflake" },
                    { new Guid("ab69a658-1720-59e5-af43-e7ec5f8a8ffc"), "backend", null, true, "Serde", "serde" },
                    { new Guid("abbead47-bde6-5a1a-a5b8-a8629393255a"), "backend", null, true, "API Platform", "api-platform" },
                    { new Guid("ade30583-4b89-5357-86ea-69dcf766d7c7"), "mobile", null, true, "Flutter", "flutter" },
                    { new Guid("ae147a9c-9c69-5c3a-8575-999287d85864"), "mobile", null, true, "UIKit", "uikit" },
                    { new Guid("b08929c7-b53d-5251-8e80-90eb602380e4"), "backend", null, true, "Alembic", "alembic" },
                    { new Guid("b08a5919-dcfe-558a-9b23-56fff03eae0d"), "devops", null, true, "Azure DevOps", "azure-devops" },
                    { new Guid("b3eac610-03ca-5423-9aff-5cf574d9e463"), "testing", null, true, "Moq", "moq" },
                    { new Guid("b42a04d2-ff07-5ce9-8b49-6e6df68d952c"), "testing", null, true, "flutter_test", "flutter-test" },
                    { new Guid("b46a37ed-ffb5-554b-beab-c7e0ff062aa1"), "backend", null, true, "Actix Web", "actix-web" },
                    { new Guid("b5505d80-b98d-5ad6-9cd9-3943319c79e4"), "lang", null, true, "YAML", "yaml" },
                    { new Guid("b59a0195-a122-5865-9479-4b077a7387e9"), "mobile", null, true, "Core Data", "core-data" },
                    { new Guid("b6159eb9-d9c6-527a-a87e-a22fdcf446bb"), "lang", null, true, "Bash", "bash" },
                    { new Guid("b72e616e-81e0-5239-8f9f-f73b21f40a72"), "data", null, true, "MySQL", "mysql" },
                    { new Guid("b81dc681-f6ca-57cb-b377-be77d8c383a8"), "backend", null, true, "ActiveRecord", "activerecord" },
                    { new Guid("b9f7ae7e-64d1-5bd4-9606-997858a09e46"), "testing", null, true, "GoogleTest", "googletest" },
                    { new Guid("ba59730f-f26f-5ff2-9abc-f4e71c14eb45"), "backend", null, true, "Entity Framework Core", "entity-framework-core" },
                    { new Guid("ba9c2f1e-6a6f-5f28-af88-150285daaa37"), "backend", null, true, "Hibernate", "hibernate" },
                    { new Guid("bc3181f2-eb04-50aa-ad12-88d06817fee9"), "lang", null, true, "PHP 8", "php-8" },
                    { new Guid("bdecce79-7f16-5801-b3c1-360ee5b73a10"), "mobile", null, true, "Combine", "combine" },
                    { new Guid("bdf5a216-52c4-598d-aebf-df87f49a000b"), "testing", null, true, "Espresso", "espresso" },
                    { new Guid("bf3c3766-5d0f-5f7a-9a06-2a4aed2a2180"), "testing", null, true, "MockK", "mockk" },
                    { new Guid("bfa45c82-081c-542e-907d-de7fb38dd8b3"), "tools", null, true, "Cargo", "cargo" },
                    { new Guid("c0c563dd-32a4-5727-8b7c-f5cdeb8a38f2"), "backend", null, true, "Eloquent ORM", "eloquent-orm" },
                    { new Guid("c313cb5c-4e89-5f2f-8bcc-acf098e8c9ac"), "devops", null, true, "Prometheus", "prometheus" },
                    { new Guid("c33cdb35-1b7d-503e-8905-14bc1e70bab4"), "lang", null, true, "C#", "csharp" },
                    { new Guid("c340807a-ad79-52da-963a-cd19779e2d2b"), "backend", null, true, "Hotwire", "hotwire" },
                    { new Guid("c5dc258d-ea61-5c1c-b620-5c5d94772afe"), "lang", null, true, "Rust", "rust" },
                    { new Guid("c62b841b-5895-5b95-8495-156ac874f31d"), "testing", null, true, "pytest", "pytest" },
                    { new Guid("c761b6ff-1d35-5ffd-bacf-61d50f6dbee9"), "testing", null, true, "pytest-django", "pytest-django" },
                    { new Guid("c8e0519c-a4bb-5345-8751-8258698cd665"), "ml", null, true, "NumPy", "numpy" },
                    { new Guid("c9e6e40c-c85d-5fb2-81a5-f4eab2a63bba"), "data", null, true, "BigQuery", "bigquery" },
                    { new Guid("cafb97ad-9006-5b28-944b-2dcaac724fa3"), "backend", null, true, "TypeORM", "typeorm" },
                    { new Guid("cc2e5616-300c-573d-906b-3565742eb387"), "backend", null, true, "Pydantic", "pydantic" },
                    { new Guid("cd44dec6-40ea-5d34-9357-84f5d21bd047"), "tools", null, true, "TestRail", "testrail" },
                    { new Guid("cd46c550-6e07-5d2d-a623-01f388282fee"), "testing", null, true, "JUnit", "junit" },
                    { new Guid("cf7d27de-dd8e-5d99-9b23-9e8847743089"), "backend", null, true, "Web API", "web-api" },
                    { new Guid("d0694834-3ed4-5aef-a053-13a7a97e06a4"), "mobile", null, true, "Hilt", "hilt" },
                    { new Guid("d2f5c6ea-f92f-5919-b01e-088aa04becb6"), "ml", null, true, "MLflow", "mlflow" },
                    { new Guid("d4a5ec4b-7dc0-5de0-8d07-d656333f9630"), "testing", null, true, "Cucumber", "cucumber" },
                    { new Guid("d4f64800-a03b-58eb-a36c-f0fe7680ebc8"), "backend", null, true, "FluentValidation", "fluentvalidation" },
                    { new Guid("d6a2d977-822c-5cfd-af96-4f6d5f9bffc2"), "mobile", null, true, "React Native", "react-native" },
                    { new Guid("d8922629-65db-5f4f-b8db-f856aa1e6d73"), "lang", null, true, "TypeScript", "typescript" },
                    { new Guid("dbac2cf1-50d5-54dc-ac45-6441266c0030"), "devops", null, true, "Kubernetes", "kubernetes" },
                    { new Guid("ddc7d0ee-bce3-536f-954c-c829b700040c"), "devops", null, true, "Docker", "docker" },
                    { new Guid("de2f4d47-e214-5794-b470-4e0b4e10f1da"), "mobile", null, true, "Swift Concurrency", "swift-concurrency" },
                    { new Guid("de5abe57-17ab-525c-b9c6-7f5462c8f0ac"), "backend", null, true, "Gradle", "gradle" },
                    { new Guid("de7c3598-f021-5610-a17c-89fbd0e4427d"), "backend", null, true, "SQLAlchemy", "sqlalchemy" },
                    { new Guid("de8dca1f-e1ca-5032-9219-bc1e2451a11b"), "testing", null, true, "Behat", "behat" },
                    { new Guid("def39a2b-1e5d-54e2-a043-77e2db1f9b71"), "frontend", null, true, "Pinia", "pinia" },
                    { new Guid("e2837c89-6ddc-557d-bdab-869c29b66351"), "backend", null, true, "Axum", "axum" },
                    { new Guid("e34c550a-570f-5b9f-8692-6230fd0d5c80"), "backend", null, true, "SQLx", "sqlx" },
                    { new Guid("e4bfc20c-9c89-5e05-acdd-4cf5d8ed0348"), "ml", null, true, "Jupyter", "jupyter" },
                    { new Guid("e7313e46-98e4-58d4-b6b4-7cd2c2192706"), "backend", null, true, "LINQ", "linq" },
                    { new Guid("e8a77d93-9271-569f-8dea-7df49c033c91"), "mobile", null, true, "Jetpack Compose", "jetpack-compose" },
                    { new Guid("e8c04a0b-9aa0-5dcf-8cc3-fb69cb0db9db"), "frontend", null, true, "Angular Material", "angular-material" },
                    { new Guid("e9992b59-b3be-5190-9209-7751ee08a64a"), "backend", null, true, "Symfony", "symfony" },
                    { new Guid("eb02e95c-625d-59e4-aec6-1dbe3dd63802"), "backend", null, true, "Spring Cloud", "spring-cloud" },
                    { new Guid("eb72603b-9db1-56ce-bfb6-d2341b3683ae"), "ml", null, true, "PyTorch", "pytorch" },
                    { new Guid("ec5d3269-b41e-5676-9b3d-5f8693fbadfa"), "backend", null, true, "FastAPI", "fastapi" },
                    { new Guid("ecf2cdf7-2ec5-51bd-ae78-d07f8e820207"), "backend", null, true, "Exposed", "exposed" },
                    { new Guid("eecf8177-75b5-5182-8324-68387be0b4e5"), "ml", null, true, "scikit-learn", "scikit-learn" },
                    { new Guid("eee8500a-2cc8-5b3c-9c9a-bdd15bac32ac"), "backend", null, true, "Prisma", "prisma" },
                    { new Guid("eefc3b1f-117e-5ce9-bb95-c13358b8f0d3"), "frontend", null, true, "NgRx", "ngrx" },
                    { new Guid("f045fd89-c2b8-5fc4-82e5-07c0aae41a97"), "mobile", null, true, "Dio", "dio" },
                    { new Guid("f0f1ac17-f403-5651-b951-185bec441340"), "mobile", null, true, "SwiftUI", "swiftui" },
                    { new Guid("f1517d3c-2e6e-5282-99e5-633aed3a6cce"), "backend", null, true, "Spring Data JPA", "spring-data-jpa" },
                    { new Guid("f37a7f54-f516-5b82-9e43-ef6f8f4409f8"), "frontend", null, true, "RxJS", "rxjs" },
                    { new Guid("f3ab289b-b81c-5b14-98e5-f099d1acddc2"), "frontend", null, true, "Redux Toolkit", "redux-toolkit" },
                    { new Guid("f4bab581-4d8f-5919-adb6-4b7912be06d7"), "mobile", null, true, "Retrofit", "retrofit" },
                    { new Guid("f5bee3d5-50f6-5a7b-8485-5a4d70390162"), "testing", null, true, "Postman", "postman" },
                    { new Guid("f9264a1d-f7e7-54da-82d3-c15f8ae81505"), "ml", null, true, "Apache Airflow", "apache-airflow" },
                    { new Guid("f92acf33-5235-5e28-85c6-d83cc4248ce0"), "backend", null, true, "REST", "rest" },
                    { new Guid("f9420c62-9df8-55db-a576-83d5a7728772"), "tools", null, true, "Allure", "allure" },
                    { new Guid("f9695eed-2ad8-5184-aeda-61f0897dcc82"), "backend", null, true, "NestJS", "nestjs" },
                    { new Guid("f97bcc35-6ae3-5def-bd1e-29a060ce8450"), "lang", null, true, "Python", "python" },
                    { new Guid("fba031a2-0aa0-5da4-ae68-ddf0753ddbc6"), "devops", null, true, "AWS Lambda", "aws-lambda" },
                    { new Guid("fd656ee8-4f88-5174-99b1-b5020d0196b1"), "testing", null, true, "JMeter", "jmeter" },
                    { new Guid("fe367b23-41fc-5d77-89c9-da3df5c3d0bf"), "mobile", null, true, "Bloc", "bloc" }
                });

            migrationBuilder.InsertData(
                schema: "profile",
                table: "SkillAliases",
                columns: new[] { "Alias", "SkillId" },
                values: new object[,]
                {
                    { "activerecord", new Guid("b81dc681-f6ca-57cb-b377-be77d8c383a8") },
                    { "actix web", new Guid("b46a37ed-ffb5-554b-beab-c7e0ff062aa1") },
                    { "actix-web", new Guid("b46a37ed-ffb5-554b-beab-c7e0ff062aa1") },
                    { "airflow", new Guid("596f6476-f7c6-5898-b490-427528780d7e") },
                    { "alembic", new Guid("b08929c7-b53d-5251-8e80-90eb602380e4") },
                    { "allure", new Guid("f9420c62-9df8-55db-a576-83d5a7728772") },
                    { "android studio", new Guid("8c9d22a1-338c-5ba7-be77-770e3785ab7a") },
                    { "android-studio", new Guid("8c9d22a1-338c-5ba7-be77-770e3785ab7a") },
                    { "angular", new Guid("2c4185a6-0dee-5324-a53e-d5eaa0951038") },
                    { "angular material", new Guid("e8c04a0b-9aa0-5dcf-8cc3-fb69cb0db9db") },
                    { "angular-material", new Guid("e8c04a0b-9aa0-5dcf-8cc3-fb69cb0db9db") },
                    { "ansible", new Guid("70ef57bc-8e1c-589a-bad9-0110150819ca") },
                    { "apache airflow", new Guid("f9264a1d-f7e7-54da-82d3-c15f8ae81505") },
                    { "apache kafka", new Guid("11c77619-063d-507e-b71e-d2d5d362d418") },
                    { "apache spark", new Guid("aaa324f5-540e-5a25-871d-03c341ebb1f7") },
                    { "apache-airflow", new Guid("f9264a1d-f7e7-54da-82d3-c15f8ae81505") },
                    { "apache-kafka", new Guid("11c77619-063d-507e-b71e-d2d5d362d418") },
                    { "apache-spark", new Guid("aaa324f5-540e-5a25-871d-03c341ebb1f7") },
                    { "api platform", new Guid("abbead47-bde6-5a1a-a5b8-a8629393255a") },
                    { "api-platform", new Guid("abbead47-bde6-5a1a-a5b8-a8629393255a") },
                    { "argo cd", new Guid("864de768-bb9b-5437-9617-c02bcb44afb7") },
                    { "argo-cd", new Guid("864de768-bb9b-5437-9617-c02bcb44afb7") },
                    { "asp.net", new Guid("3a2c398e-5261-59eb-8488-b8ff2591e809") },
                    { "asp.net core", new Guid("3a2c398e-5261-59eb-8488-b8ff2591e809") },
                    { "asp.net core web api", new Guid("3a2c398e-5261-59eb-8488-b8ff2591e809") },
                    { "aspnet-core", new Guid("3a2c398e-5261-59eb-8488-b8ff2591e809") },
                    { "asyncio", new Guid("5449a2be-f016-5baa-b1f4-10335c93c78c") },
                    { "automapper", new Guid("1db52fcf-a58d-5b22-85f6-d07768bb338a") },
                    { "aws", new Guid("43ac1c0a-730f-5156-9bb2-11b664448f0e") },
                    { "aws lambda", new Guid("fba031a2-0aa0-5da4-ae68-ddf0753ddbc6") },
                    { "aws sagemaker", new Guid("7aa1cefb-010c-58fe-bbe1-4f756c2425af") },
                    { "aws-lambda", new Guid("fba031a2-0aa0-5da4-ae68-ddf0753ddbc6") },
                    { "aws-sagemaker", new Guid("7aa1cefb-010c-58fe-bbe1-4f756c2425af") },
                    { "axum", new Guid("e2837c89-6ddc-557d-bdab-869c29b66351") },
                    { "azure", new Guid("079f890d-6170-5c94-bba7-74ea59a5246a") },
                    { "azure devops", new Guid("b08a5919-dcfe-558a-9b23-56fff03eae0d") },
                    { "azure service bus", new Guid("92257b8e-3176-57ac-b124-cd9e63085031") },
                    { "azure-devops", new Guid("b08a5919-dcfe-558a-9b23-56fff03eae0d") },
                    { "azure-service-bus", new Guid("92257b8e-3176-57ac-b124-cd9e63085031") },
                    { "bash", new Guid("b6159eb9-d9c6-527a-a87e-a22fdcf446bb") },
                    { "behat", new Guid("de8dca1f-e1ca-5032-9219-bc1e2451a11b") },
                    { "bigquery", new Guid("c9e6e40c-c85d-5fb2-81a5-f4eab2a63bba") },
                    { "blazor", new Guid("3a5708bb-e3e7-55d0-b5e6-e3ec02a8fdcd") },
                    { "bloc", new Guid("fe367b23-41fc-5d77-89c9-da3df5c3d0bf") },
                    { "boost", new Guid("02ec1301-567d-5410-bf36-c283980d62e2") },
                    { "bunit", new Guid("485a297e-5a01-5b73-b282-935a569a2b79") },
                    { "c", new Guid("5243ab9b-9572-5d1e-986a-883215b3f997") },
                    { "c sharp", new Guid("c33cdb35-1b7d-503e-8905-14bc1e70bab4") },
                    { "c#", new Guid("c33cdb35-1b7d-503e-8905-14bc1e70bab4") },
                    { "c++", new Guid("63e0eb81-0463-5e8e-9972-76a97da7b2b3") },
                    { "c++17/20", new Guid("63e0eb81-0463-5e8e-9972-76a97da7b2b3") },
                    { "capybara", new Guid("2dddf268-27f6-5d1d-b6e8-013509b6531d") },
                    { "cargo", new Guid("bfa45c82-081c-542e-907d-de7fb38dd8b3") },
                    { "celery", new Guid("660a83e3-673c-5325-8088-53aa93f491ec") },
                    { "clippy", new Guid("5d667d79-76cd-5334-b010-ac8fd1c5eec8") },
                    { "cmake", new Guid("3cf24880-a4cc-5d5d-aeb6-8da414d5499b") },
                    { "combine", new Guid("bdecce79-7f16-5801-b3c1-360ee5b73a10") },
                    { "composer", new Guid("410b21c2-95a0-5274-a9ae-c9cab11922b4") },
                    { "core data", new Guid("b59a0195-a122-5865-9479-4b077a7387e9") },
                    { "core-data", new Guid("b59a0195-a122-5865-9479-4b077a7387e9") },
                    { "coroutines", new Guid("653237a2-cac2-5c2f-883e-f10a983389ab") },
                    { "cpp", new Guid("63e0eb81-0463-5e8e-9972-76a97da7b2b3") },
                    { "cpp17-20", new Guid("63e0eb81-0463-5e8e-9972-76a97da7b2b3") },
                    { "csharp", new Guid("c33cdb35-1b7d-503e-8905-14bc1e70bab4") },
                    { "css", new Guid("6fd6d26b-81ce-5aa8-a33c-a908b3289b98") },
                    { "css3", new Guid("6fd6d26b-81ce-5aa8-a33c-a908b3289b98") },
                    { "cucumber", new Guid("d4a5ec4b-7dc0-5de0-8d07-d656333f9630") },
                    { "cypress", new Guid("0763f02c-77fa-5fa1-af1f-9a14367f79a7") },
                    { "dart", new Guid("99b82147-9052-51a5-a5ec-04f5d9d2d64f") },
                    { "databricks", new Guid("54983b42-94d6-5b33-a8b8-b955e2814bd4") },
                    { "dbt", new Guid("5c790de6-8daf-59ed-a62e-231d512e6de8") },
                    { "detox", new Guid("8c57e16b-e0e9-5dc1-bf03-f34652869de6") },
                    { "dio", new Guid("f045fd89-c2b8-5fc4-82e5-07c0aae41a97") },
                    { "django", new Guid("67d6247d-467d-5617-a64e-f686b69bb219") },
                    { "django rest framework", new Guid("05d05251-da39-5e1f-89ca-0b31073eccbf") },
                    { "django-rest-framework", new Guid("05d05251-da39-5e1f-89ca-0b31073eccbf") },
                    { "docker", new Guid("ddc7d0ee-bce3-536f-954c-c829b700040c") },
                    { "doctrine orm", new Guid("5569b7e5-04e6-5abe-a1c8-067f2e4b57e7") },
                    { "doctrine-orm", new Guid("5569b7e5-04e6-5abe-a1c8-067f2e4b57e7") },
                    { "dotnet", new Guid("c33cdb35-1b7d-503e-8905-14bc1e70bab4") },
                    { "echo", new Guid("51cdd4d2-b7b0-5caf-abe5-a54138e8e7ae") },
                    { "ecmascript", new Guid("2d13f296-c1ab-5a93-8e43-3cf1b018ead4") },
                    { "ef core", new Guid("ba59730f-f26f-5ff2-9abc-f4e71c14eb45") },
                    { "efcore", new Guid("ba59730f-f26f-5ff2-9abc-f4e71c14eb45") },
                    { "elk stack", new Guid("8c5c1607-0c80-5213-b9bb-8d52a87aae9c") },
                    { "elk-stack", new Guid("8c5c1607-0c80-5213-b9bb-8d52a87aae9c") },
                    { "eloquent orm", new Guid("c0c563dd-32a4-5727-8b7c-f5cdeb8a38f2") },
                    { "eloquent-orm", new Guid("c0c563dd-32a4-5727-8b7c-f5cdeb8a38f2") },
                    { "entity framework", new Guid("ba59730f-f26f-5ff2-9abc-f4e71c14eb45") },
                    { "entity framework core", new Guid("ba59730f-f26f-5ff2-9abc-f4e71c14eb45") },
                    { "entity-framework-core", new Guid("ba59730f-f26f-5ff2-9abc-f4e71c14eb45") },
                    { "espresso", new Guid("bdf5a216-52c4-598d-aebf-df87f49a000b") },
                    { "expo", new Guid("7b26c702-9edf-5862-9e80-c03ff987659f") },
                    { "exposed", new Guid("ecf2cdf7-2ec5-51bd-ae78-d07f8e820207") },
                    { "express", new Guid("04dc74a8-ded8-5bea-ba80-a53b24fc3591") },
                    { "factory boy", new Guid("17101615-2c1b-5022-a272-5d70167e11f7") },
                    { "factory-boy", new Guid("17101615-2c1b-5022-a272-5d70167e11f7") },
                    { "fastapi", new Guid("ec5d3269-b41e-5676-9b3d-5f8693fbadfa") },
                    { "fastlane", new Guid("4280472e-983a-599a-916c-c758ba077235") },
                    { "figma", new Guid("928070b7-7c19-54b8-b6a7-c88fbee89cb7") },
                    { "firebase", new Guid("6e25c766-8b1f-57b5-8d9a-30d8b5d7e0eb") },
                    { "flow", new Guid("71ac4142-2391-5a4e-bcb9-3dd356587b94") },
                    { "fluentvalidation", new Guid("d4f64800-a03b-58eb-a36c-f0fe7680ebc8") },
                    { "flutter", new Guid("ade30583-4b89-5357-86ea-69dcf766d7c7") },
                    { "flutter_test", new Guid("b42a04d2-ff07-5ce9-8b49-6e6df68d952c") },
                    { "flutter-test", new Guid("b42a04d2-ff07-5ce9-8b49-6e6df68d952c") },
                    { "gdb", new Guid("68f563ef-9dd6-5d3f-9d1f-64d9e3751136") },
                    { "gh actions", new Guid("3a88f3dd-9d46-59ea-bc21-7fbc0b83190f") },
                    { "gin", new Guid("99cc89c4-d94e-512b-8fd1-e8b476d5c5e8") },
                    { "github actions", new Guid("3a88f3dd-9d46-59ea-bc21-7fbc0b83190f") },
                    { "github-actions", new Guid("3a88f3dd-9d46-59ea-bc21-7fbc0b83190f") },
                    { "gitlab ci", new Guid("a2ff1512-04f3-5b60-b88b-bdb229a2f1e2") },
                    { "gitlab-ci", new Guid("a2ff1512-04f3-5b60-b88b-bdb229a2f1e2") },
                    { "go", new Guid("0599ca5f-e47e-5da9-85b3-fb487e8abe85") },
                    { "golang", new Guid("0599ca5f-e47e-5da9-85b3-fb487e8abe85") },
                    { "googletest", new Guid("b9f7ae7e-64d1-5bd4-9606-997858a09e46") },
                    { "gorm", new Guid("32c37299-bd3d-5387-9a63-5ee4b5f52737") },
                    { "gradle", new Guid("de5abe57-17ab-525c-b9c6-7f5462c8f0ac") },
                    { "grafana", new Guid("0c6ce65c-06a3-5965-aed1-f632cd8375d3") },
                    { "graphql", new Guid("94c517cf-7833-5fb0-bb4b-a31e780a4762") },
                    { "grpc", new Guid("66dfa582-5bf3-5aba-9f27-224848e65ec1") },
                    { "gunicorn", new Guid("a69324c9-d431-5727-a434-50ccb2ddffb1") },
                    { "helm", new Guid("07152c54-8b3e-5650-8a8d-f333d99d524f") },
                    { "hibernate", new Guid("ba9c2f1e-6a6f-5f28-af88-150285daaa37") },
                    { "hilt", new Guid("d0694834-3ed4-5aef-a053-13a7a97e06a4") },
                    { "hotwire", new Guid("c340807a-ad79-52da-963a-cd19779e2d2b") },
                    { "html", new Guid("2c6cfd12-6d37-5e60-b8ea-a710771035a5") },
                    { "html5", new Guid("2c6cfd12-6d37-5e60-b8ea-a710771035a5") },
                    { "httpx", new Guid("82e0018e-aba6-57a2-b552-7d289928217c") },
                    { "inertia.js", new Guid("0e5b59e7-3ca0-514f-bcea-d51b5e3a039d") },
                    { "inertiajs", new Guid("0e5b59e7-3ca0-514f-bcea-d51b5e3a039d") },
                    { "jasmine", new Guid("1c7f44f0-7e8f-51a3-9dd2-fea0d83fc0ef") },
                    { "java", new Guid("6789db9a-9e89-5170-8e38-3261ae06efaa") },
                    { "javascript", new Guid("2d13f296-c1ab-5a93-8e43-3cf1b018ead4") },
                    { "jenkins", new Guid("28760467-885f-507d-8ed2-1f363522a73e") },
                    { "jest", new Guid("83bad292-4fe9-50d0-a8fa-e0c30cb8e5c9") },
                    { "jetpack", new Guid("e8a77d93-9271-569f-8dea-7df49c033c91") },
                    { "jetpack compose", new Guid("e8a77d93-9271-569f-8dea-7df49c033c91") },
                    { "jetpack-compose", new Guid("e8a77d93-9271-569f-8dea-7df49c033c91") },
                    { "jira", new Guid("2200b527-46fb-5cc3-ba2b-460ffb64f5cc") },
                    { "jmeter", new Guid("fd656ee8-4f88-5174-99b1-b5020d0196b1") },
                    { "js", new Guid("2d13f296-c1ab-5a93-8e43-3cf1b018ead4") },
                    { "junit", new Guid("cd46c550-6e07-5d2d-a623-01f388282fee") },
                    { "junit 5", new Guid("52cffa3b-5b94-5597-8f0b-8cf1c3223cd8") },
                    { "junit-5", new Guid("52cffa3b-5b94-5597-8f0b-8cf1c3223cd8") },
                    { "jupyter", new Guid("e4bfc20c-9c89-5e05-acdd-4cf5d8ed0348") },
                    { "k8s", new Guid("dbac2cf1-50d5-54dc-ac45-6441266c0030") },
                    { "kafka", new Guid("11c77619-063d-507e-b71e-d2d5d362d418") },
                    { "karma", new Guid("046826a2-260b-59cd-b788-5b4a72489a68") },
                    { "kotest", new Guid("539c76ba-1ec9-511a-9216-50e1c30b331a") },
                    { "kotlin", new Guid("7dcf9031-ca8b-5138-b056-4b9d6c818f48") },
                    { "ktor", new Guid("7cae99d9-cdf7-536e-9767-2d53ec497b83") },
                    { "kubernetes", new Guid("dbac2cf1-50d5-54dc-ac45-6441266c0030") },
                    { "laravel", new Guid("8af15576-9d21-5e33-b230-a9312dee9c5a") },
                    { "linq", new Guid("e7313e46-98e4-58d4-b6b4-7cd2c2192706") },
                    { "linux", new Guid("8c1510cc-9125-56a6-9a21-98a008e1bc85") },
                    { "livewire", new Guid("3dc7cc63-d25c-57a7-9658-d98667c5614b") },
                    { "maven", new Guid("5b911655-194c-56a7-a4fd-bffa11e211bd") },
                    { "mediatr", new Guid("70deee7f-6842-5a00-bf5e-43b02d7a881f") },
                    { "microsoft sql server", new Guid("357f293f-ec2e-54df-9b44-59ce2aabdd02") },
                    { "mlflow", new Guid("d2f5c6ea-f92f-5919-b01e-088aa04becb6") },
                    { "mockito", new Guid("06c7fb57-5acd-50af-8667-f06d52751f61") },
                    { "mockk", new Guid("bf3c3766-5d0f-5f7a-9a06-2a4aed2a2180") },
                    { "mongo", new Guid("85f0dcb3-c74f-5207-aaed-00307f60c922") },
                    { "mongodb", new Guid("85f0dcb3-c74f-5207-aaed-00307f60c922") },
                    { "moq", new Guid("b3eac610-03ca-5423-9aff-5cf574d9e463") },
                    { "ms sql server", new Guid("357f293f-ec2e-54df-9b44-59ce2aabdd02") },
                    { "ms-sql-server", new Guid("357f293f-ec2e-54df-9b44-59ce2aabdd02") },
                    { "mssql", new Guid("357f293f-ec2e-54df-9b44-59ce2aabdd02") },
                    { "mudblazor", new Guid("80bf45ad-f63d-5575-9dd2-00873ce7c4c8") },
                    { "mvvm", new Guid("2c821201-ebdd-5ad5-b4cd-fbe62b40861b") },
                    { "mysql", new Guid("b72e616e-81e0-5239-8f9f-f73b21f40a72") },
                    { "nats", new Guid("3c221788-79c2-5823-82cb-0cc92908cfea") },
                    { "nestjs", new Guid("f9695eed-2ad8-5184-aeda-61f0897dcc82") },
                    { "next", new Guid("29a930ab-2ce1-5300-8c7e-038ad49cf5d9") },
                    { "next js", new Guid("29a930ab-2ce1-5300-8c7e-038ad49cf5d9") },
                    { "next.js", new Guid("29a930ab-2ce1-5300-8c7e-038ad49cf5d9") },
                    { "nextjs", new Guid("29a930ab-2ce1-5300-8c7e-038ad49cf5d9") },
                    { "nginx", new Guid("562d8017-9390-537a-bcf5-26cd9f5f719b") },
                    { "ngrx", new Guid("eefc3b1f-117e-5ce9-bb95-c13358b8f0d3") },
                    { "node", new Guid("72e6b58a-eb53-53a9-af74-adfce3c8fafe") },
                    { "node js", new Guid("72e6b58a-eb53-53a9-af74-adfce3c8fafe") },
                    { "node.js", new Guid("72e6b58a-eb53-53a9-af74-adfce3c8fafe") },
                    { "nodejs", new Guid("72e6b58a-eb53-53a9-af74-adfce3c8fafe") },
                    { "numpy", new Guid("c8e0519c-a4bb-5345-8751-8258698cd665") },
                    { "nunit", new Guid("aa9c36f7-bcc2-5721-9ec0-c9c628eb4bd1") },
                    { "nuxt", new Guid("092827ca-063b-5b33-819d-74f22aec7f70") },
                    { "nx", new Guid("94f19ce7-ec73-5fac-9a1e-4a3288201277") },
                    { "oracle", new Guid("a6bed04c-278d-53d4-97c1-79ce73ace33e") },
                    { "pandas", new Guid("33641336-db7b-59e0-955c-64452cef4847") },
                    { "pest", new Guid("5c5e1522-32c7-5b17-afb9-74aceb805350") },
                    { "php 8", new Guid("bc3181f2-eb04-50aa-ad12-88d06817fee9") },
                    { "php-8", new Guid("bc3181f2-eb04-50aa-ad12-88d06817fee9") },
                    { "phpunit", new Guid("779b3926-cef6-500e-943c-9fb5d8c10114") },
                    { "pinia", new Guid("def39a2b-1e5d-54e2-a043-77e2db1f9b71") },
                    { "playwright", new Guid("7ea7e62e-21b6-5281-9d2c-0ec6556d9754") },
                    { "postgres", new Guid("4120bb7b-8bd1-527c-8709-8301e87227fa") },
                    { "postgresql", new Guid("4120bb7b-8bd1-527c-8709-8301e87227fa") },
                    { "postman", new Guid("f5bee3d5-50f6-5a7b-8485-5a4d70390162") },
                    { "prisma", new Guid("eee8500a-2cc8-5b3c-9c9a-bdd15bac32ac") },
                    { "prometheus", new Guid("c313cb5c-4e89-5f2f-8bcc-acf098e8c9ac") },
                    { "protobuf", new Guid("5b6bab69-ba7f-5989-9e34-3b8980f7e43e") },
                    { "psql", new Guid("4120bb7b-8bd1-527c-8709-8301e87227fa") },
                    { "py", new Guid("f97bcc35-6ae3-5def-bd1e-29a060ce8450") },
                    { "pydantic", new Guid("cc2e5616-300c-573d-906b-3565742eb387") },
                    { "pyspark", new Guid("aaa324f5-540e-5a25-871d-03c341ebb1f7") },
                    { "pytest", new Guid("c62b841b-5895-5b95-8495-156ac874f31d") },
                    { "pytest-django", new Guid("c761b6ff-1d35-5ffd-bacf-61d50f6dbee9") },
                    { "python", new Guid("f97bcc35-6ae3-5def-bd1e-29a060ce8450") },
                    { "python3", new Guid("f97bcc35-6ae3-5def-bd1e-29a060ce8450") },
                    { "pytorch", new Guid("eb72603b-9db1-56ce-bfb6-d2341b3683ae") },
                    { "qt", new Guid("4d5957d5-a39c-5c03-a13e-7941c1912a40") },
                    { "rabbit", new Guid("68da1267-af82-5800-9f85-535b7dc0a598") },
                    { "rabbitmq", new Guid("68da1267-af82-5800-9f85-535b7dc0a598") },
                    { "razor", new Guid("39667e3c-bc88-510c-86b5-6ba34842de23") },
                    { "react", new Guid("609f7682-7927-5013-ad05-fb56ed264aa6") },
                    { "react js", new Guid("609f7682-7927-5013-ad05-fb56ed264aa6") },
                    { "react native", new Guid("d6a2d977-822c-5cfd-af96-4f6d5f9bffc2") },
                    { "react navigation", new Guid("644430d6-cc0a-5bbd-a87e-98534e91b05e") },
                    { "react testing library", new Guid("6cb478b7-2f65-5a8d-ab86-61b34166a2b1") },
                    { "react-native", new Guid("d6a2d977-822c-5cfd-af96-4f6d5f9bffc2") },
                    { "react-navigation", new Guid("644430d6-cc0a-5bbd-a87e-98534e91b05e") },
                    { "react-testing-library", new Guid("6cb478b7-2f65-5a8d-ab86-61b34166a2b1") },
                    { "reactjs", new Guid("609f7682-7927-5013-ad05-fb56ed264aa6") },
                    { "redis", new Guid("70a0432d-6a0c-5cc8-8d51-253744571a5f") },
                    { "redux toolkit", new Guid("f3ab289b-b81c-5b14-98e5-f099d1acddc2") },
                    { "redux-toolkit", new Guid("f3ab289b-b81c-5b14-98e5-f099d1acddc2") },
                    { "rest", new Guid("f92acf33-5235-5e28-85c6-d83cc4248ce0") },
                    { "rest assured", new Guid("16e4eda5-cffa-56e0-9d21-b501283beebc") },
                    { "rest-assured", new Guid("16e4eda5-cffa-56e0-9d21-b501283beebc") },
                    { "retrofit", new Guid("f4bab581-4d8f-5919-adb6-4b7912be06d7") },
                    { "riverpod", new Guid("5a28b230-35a1-582e-85a6-fe43c98414aa") },
                    { "room", new Guid("81186318-e086-59c8-9ca0-30ea42144d35") },
                    { "rspec", new Guid("2a85c583-8cf6-59e1-bab1-0f77012f2de9") },
                    { "ruby", new Guid("4ce47af5-8c17-59a4-b705-c534de6648ba") },
                    { "ruby on rails", new Guid("20435495-2d9e-5c8b-b382-2c12dc71b19b") },
                    { "ruby-on-rails", new Guid("20435495-2d9e-5c8b-b382-2c12dc71b19b") },
                    { "rust", new Guid("c5dc258d-ea61-5c1c-b620-5c5d94772afe") },
                    { "rxjs", new Guid("f37a7f54-f516-5b82-9e43-ef6f8f4409f8") },
                    { "scala", new Guid("3d45f2c5-6291-53ff-a613-655de15b88d3") },
                    { "scikit-learn", new Guid("eecf8177-75b5-5182-8324-68387be0b4e5") },
                    { "scss", new Guid("122445b3-dc19-5326-8959-4fccd8f9ac0f") },
                    { "selenium webdriver", new Guid("9ddbdfba-dadf-5138-956c-5362998a2e01") },
                    { "selenium-webdriver", new Guid("9ddbdfba-dadf-5138-956c-5362998a2e01") },
                    { "serde", new Guid("ab69a658-1720-59e5-af43-e7ec5f8a8ffc") },
                    { "sidekiq", new Guid("5137b32c-fd19-5834-b729-ef0d6a88ca22") },
                    { "signalr", new Guid("9350e948-745f-58ea-8bdb-9b3a3f154caf") },
                    { "sklearn", new Guid("eecf8177-75b5-5182-8324-68387be0b4e5") },
                    { "snowflake", new Guid("ab0eef20-2b46-5bf8-aef1-5ad8e365c0ff") },
                    { "spark", new Guid("aaa324f5-540e-5a25-871d-03c341ebb1f7") },
                    { "spring boot", new Guid("1d010dae-f4e4-597b-ad1e-57be7d1e2822") },
                    { "spring cloud", new Guid("eb02e95c-625d-59e4-aec6-1dbe3dd63802") },
                    { "spring data jpa", new Guid("f1517d3c-2e6e-5282-99e5-633aed3a6cce") },
                    { "spring security", new Guid("2bcac45d-f71f-5668-8481-fc2c49929d22") },
                    { "spring-boot", new Guid("1d010dae-f4e4-597b-ad1e-57be7d1e2822") },
                    { "spring-cloud", new Guid("eb02e95c-625d-59e4-aec6-1dbe3dd63802") },
                    { "spring-data-jpa", new Guid("f1517d3c-2e6e-5282-99e5-633aed3a6cce") },
                    { "spring-security", new Guid("2bcac45d-f71f-5668-8481-fc2c49929d22") },
                    { "sql", new Guid("3c3b29bc-17ad-57f0-92bd-ee6207ee36e0") },
                    { "sql server", new Guid("357f293f-ec2e-54df-9b44-59ce2aabdd02") },
                    { "sqlalchemy", new Guid("de7c3598-f021-5610-a17c-89fbd0e4427d") },
                    { "sqlx", new Guid("e34c550a-570f-5b9f-8692-6230fd0d5c80") },
                    { "stl", new Guid("5ae5e705-9e3c-50b9-9bde-67145cfc9507") },
                    { "storybook", new Guid("8d2385a7-a780-5054-ba4a-80094ec87735") },
                    { "supertest", new Guid("0c6ccf25-7f0f-5822-8516-2bf03f609d40") },
                    { "swift", new Guid("609732c5-0205-5856-ab9b-3908fbb0b20a") },
                    { "swift concurrency", new Guid("de2f4d47-e214-5794-b470-4e0b4e10f1da") },
                    { "swift-concurrency", new Guid("de2f4d47-e214-5794-b470-4e0b4e10f1da") },
                    { "swiftui", new Guid("f0f1ac17-f403-5651-b951-185bec441340") },
                    { "symfony", new Guid("e9992b59-b3be-5190-9209-7751ee08a64a") },
                    { "t-sql", new Guid("357f293f-ec2e-54df-9b44-59ce2aabdd02") },
                    { "tailwind css", new Guid("02c12daa-9c3e-541e-843d-4e2a128f5368") },
                    { "tailwind-css", new Guid("02c12daa-9c3e-541e-843d-4e2a128f5368") },
                    { "tanstack query", new Guid("773e0f04-4206-5673-9116-627f66771036") },
                    { "tanstack-query", new Guid("773e0f04-4206-5673-9116-627f66771036") },
                    { "terraform", new Guid("0ca2b28a-f5d5-58ce-b2fd-4e6e02eec48e") },
                    { "testcontainers", new Guid("98ae6913-42e4-51c2-a59e-a00caae7a12a") },
                    { "testrail", new Guid("cd44dec6-40ea-5d34-9357-84f5d21bd047") },
                    { "tf", new Guid("0ca2b28a-f5d5-58ce-b2fd-4e6e02eec48e") },
                    { "tokio", new Guid("99692263-021a-5b98-addf-90d3875b9585") },
                    { "ts", new Guid("d8922629-65db-5f4f-b8db-f856aa1e6d73") },
                    { "twig", new Guid("71e9d64d-ba3b-5fa3-bda1-205fad95c7e3") },
                    { "typeorm", new Guid("cafb97ad-9006-5b28-944b-2dcaac724fa3") },
                    { "typescript", new Guid("d8922629-65db-5f4f-b8db-f856aa1e6d73") },
                    { "uikit", new Guid("ae147a9c-9c69-5c3a-8575-999287d85864") },
                    { "uvicorn", new Guid("3918f29c-f1a3-5595-b200-857d5df953b9") },
                    { "valgrind", new Guid("02db1090-6eb5-549b-9f2c-dd3d7862a844") },
                    { "vite", new Guid("792d6a2e-2c2d-5620-a538-c1559f235bc7") },
                    { "vitest", new Guid("a1f78f93-0fa2-5ca4-aadf-96054b835c5f") },
                    { "vue", new Guid("75e0b52c-b23c-5934-8214-292f62a10710") },
                    { "vue 3", new Guid("9a0e682f-f9ba-53c5-851b-5ef1be94fdc7") },
                    { "vue js", new Guid("75e0b52c-b23c-5934-8214-292f62a10710") },
                    { "vue-3", new Guid("9a0e682f-f9ba-53c5-851b-5ef1be94fdc7") },
                    { "vue.js", new Guid("75e0b52c-b23c-5934-8214-292f62a10710") },
                    { "vuejs", new Guid("75e0b52c-b23c-5934-8214-292f62a10710") },
                    { "web api", new Guid("cf7d27de-dd8e-5d99-9b23-9e8847743089") },
                    { "web-api", new Guid("cf7d27de-dd8e-5d99-9b23-9e8847743089") },
                    { "xcode", new Guid("7956e4b0-84e3-567a-b0e0-dccdcf915324") },
                    { "xctest", new Guid("58b47c6f-1bed-5903-82cb-d6002fcddae2") },
                    { "xunit", new Guid("9677b008-1fc8-584a-8d5a-37d05735bbee") },
                    { "yaml", new Guid("b5505d80-b98d-5ad6-9cd9-3943319c79e4") }
                });

            migrationBuilder.CreateIndex(
                name: "IX_Certifications_UserId",
                schema: "profile",
                table: "Certifications",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_Educations_UserId",
                schema: "profile",
                table: "Educations",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_ExperienceBullets_ExperienceId_SortOrder",
                schema: "profile",
                table: "ExperienceBullets",
                columns: new[] { "ExperienceId", "SortOrder" });

            migrationBuilder.CreateIndex(
                name: "IX_ExperienceBullets_UserId",
                schema: "profile",
                table: "ExperienceBullets",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_Experiences_UserId",
                schema: "profile",
                table: "Experiences",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_Languages_UserId",
                schema: "profile",
                table: "Languages",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_ProjectElements_ProjectId_SortOrder",
                schema: "profile",
                table: "ProjectElements",
                columns: new[] { "ProjectId", "SortOrder" });

            migrationBuilder.CreateIndex(
                name: "IX_ProjectElements_UserId",
                schema: "profile",
                table: "ProjectElements",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_Projects_UserId",
                schema: "profile",
                table: "Projects",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_SkillAliases_SkillId",
                schema: "profile",
                table: "SkillAliases",
                column: "SkillId");

            migrationBuilder.CreateIndex(
                name: "IX_Skills_Slug",
                schema: "profile",
                table: "Skills",
                column: "Slug",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_UserSkills_SkillId",
                schema: "profile",
                table: "UserSkills",
                column: "SkillId");

            migrationBuilder.CreateIndex(
                name: "IX_UserSkills_UserId",
                schema: "profile",
                table: "UserSkills",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_UserSkills_UserId_SkillId",
                schema: "profile",
                table: "UserSkills",
                columns: new[] { "UserId", "SkillId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Certifications",
                schema: "profile");

            migrationBuilder.DropTable(
                name: "Educations",
                schema: "profile");

            migrationBuilder.DropTable(
                name: "ExperienceBullets",
                schema: "profile");

            migrationBuilder.DropTable(
                name: "Languages",
                schema: "profile");

            migrationBuilder.DropTable(
                name: "ProjectElements",
                schema: "profile");

            migrationBuilder.DropTable(
                name: "SkillAliases",
                schema: "profile");

            migrationBuilder.DropTable(
                name: "UserSkills",
                schema: "profile");

            migrationBuilder.DropTable(
                name: "Experiences",
                schema: "profile");

            migrationBuilder.DropTable(
                name: "Projects",
                schema: "profile");

            migrationBuilder.DropTable(
                name: "Skills",
                schema: "profile");
        }
    }
}
