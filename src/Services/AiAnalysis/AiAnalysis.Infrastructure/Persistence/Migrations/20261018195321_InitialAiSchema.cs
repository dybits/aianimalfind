using System;
using Microsoft.Data.SqlTypes;
using Microsoft.EntityFrameworkCore.Migrations;
using NetTopologySuite.Geometries;

#nullable disable

namespace AiAnalysis.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InitialAiSchema : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "ai");

            migrationBuilder.CreateTable(
                name: "DailyUsage",
                schema: "ai",
                columns: table => new
                {
                    Day = table.Column<DateOnly>(type: "date", nullable: false),
                    ClaudeCalls = table.Column<int>(type: "int", nullable: false),
                    EmbeddingCalls = table.Column<int>(type: "int", nullable: false),
                    InputTokens = table.Column<long>(type: "bigint", nullable: false),
                    OutputTokens = table.Column<long>(type: "bigint", nullable: false),
                    CacheReadTokens = table.Column<long>(type: "bigint", nullable: false),
                    CostMicroUsd = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DailyUsage", x => x.Day);
                });

            migrationBuilder.CreateTable(
                name: "Listings",
                schema: "ai",
                columns: table => new
                {
                    ListingId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SourceVersion = table.Column<long>(type: "bigint", nullable: false),
                    Status = table.Column<byte>(type: "tinyint", nullable: false),
                    ListingType = table.Column<byte>(type: "tinyint", nullable: false),
                    Species = table.Column<byte>(type: "tinyint", nullable: false),
                    OccurredOn = table.Column<DateOnly>(type: "date", nullable: false),
                    Location = table.Column<Point>(type: "geography", nullable: false),
                    AuthorRef = table.Column<byte[]>(type: "binary(32)", nullable: false),
                    StatusSince = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    PurgeAfter = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    AnalysisState = table.Column<byte>(type: "tinyint", nullable: false),
                    Notice = table.Column<byte>(type: "tinyint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Listings", x => x.ListingId);
                    table.CheckConstraint("CK_Listings_AnalysisState", "[AnalysisState] BETWEEN 0 AND 5");
                    table.CheckConstraint("CK_Listings_ListingType", "[ListingType] IN (1, 2)");
                    table.CheckConstraint("CK_Listings_Notice", "[Notice] IN (0, 1)");
                    table.CheckConstraint("CK_Listings_Species", "[Species] IN (1, 2, 3, 4)");
                    table.CheckConstraint("CK_Listings_Status", "[Status] IN (1, 2, 3)");
                });

            migrationBuilder.CreateTable(
                name: "ListingEmbeddings",
                schema: "ai",
                columns: table => new
                {
                    ListingId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ModelId = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                    Vector = table.Column<SqlVector<float>>(type: "vector(1536)", nullable: false),
                    TraitsHash = table.Column<byte[]>(type: "binary(32)", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ListingEmbeddings", x => x.ListingId);
                    table.ForeignKey(
                        name: "FK_ListingEmbeddings_Listings_ListingId",
                        column: x => x.ListingId,
                        principalSchema: "ai",
                        principalTable: "Listings",
                        principalColumn: "ListingId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ListingTraits",
                schema: "ai",
                columns: table => new
                {
                    ListingId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DetectedSpecies = table.Column<byte>(type: "tinyint", nullable: true),
                    SpeciesConfidence = table.Column<double>(type: "float", nullable: true),
                    BreedGuess = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: true),
                    BreedConfidence = table.Column<double>(type: "float", nullable: true),
                    Size = table.Column<byte>(type: "tinyint", nullable: true),
                    SizeConfidence = table.Column<double>(type: "float", nullable: true),
                    Collar = table.Column<byte>(type: "tinyint", nullable: true),
                    CollarDescription = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: true),
                    CollarConfidence = table.Column<double>(type: "float", nullable: true),
                    Markings = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    MarkingsConfidence = table.Column<double>(type: "float", nullable: true),
                    Description = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: false),
                    TraitsHash = table.Column<byte[]>(type: "binary(32)", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ListingTraits", x => x.ListingId);
                    table.CheckConstraint("CK_ListingTraits_Collar", "[Collar] IS NULL OR [Collar] IN (1, 2)");
                    table.CheckConstraint("CK_ListingTraits_DetectedSpecies", "[DetectedSpecies] IS NULL OR [DetectedSpecies] IN (1, 2, 3, 4)");
                    table.CheckConstraint("CK_ListingTraits_Size", "[Size] IS NULL OR [Size] IN (1, 2, 3)");
                    table.ForeignKey(
                        name: "FK_ListingTraits_Listings_ListingId",
                        column: x => x.ListingId,
                        principalSchema: "ai",
                        principalTable: "Listings",
                        principalColumn: "ListingId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ListingWork",
                schema: "ai",
                columns: table => new
                {
                    ListingId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RequestedVersion = table.Column<long>(type: "bigint", nullable: false),
                    ProcessedVersion = table.Column<long>(type: "bigint", nullable: false),
                    LeaseOwner = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    LeaseUntil = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CyclesDay = table.Column<DateOnly>(type: "date", nullable: true),
                    CyclesToday = table.Column<byte>(type: "tinyint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ListingWork", x => x.ListingId);
                    table.ForeignKey(
                        name: "FK_ListingWork_Listings_ListingId",
                        column: x => x.ListingId,
                        principalSchema: "ai",
                        principalTable: "Listings",
                        principalColumn: "ListingId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Photos",
                schema: "ai",
                columns: table => new
                {
                    PhotoId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ListingId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Position = table.Column<byte>(type: "tinyint", nullable: false),
                    State = table.Column<byte>(type: "tinyint", nullable: false),
                    DeferredUntil = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    FailCount = table.Column<byte>(type: "tinyint", nullable: false),
                    LastAttemptAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Photos", x => x.PhotoId);
                    table.CheckConstraint("CK_Photos_Position", "[Position] BETWEEN 0 AND 4");
                    table.CheckConstraint("CK_Photos_State", "[State] BETWEEN 0 AND 4");
                    table.ForeignKey(
                        name: "FK_Photos_Listings_ListingId",
                        column: x => x.ListingId,
                        principalSchema: "ai",
                        principalTable: "Listings",
                        principalColumn: "ListingId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ListingTraitColours",
                schema: "ai",
                columns: table => new
                {
                    ListingId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Ordinal = table.Column<byte>(type: "tinyint", nullable: false),
                    Colour = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    Confidence = table.Column<double>(type: "float", nullable: false),
                    IsAlternative = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ListingTraitColours", x => new { x.ListingId, x.Ordinal });
                    table.ForeignKey(
                        name: "FK_ListingTraitColours_ListingTraits_ListingId",
                        column: x => x.ListingId,
                        principalSchema: "ai",
                        principalTable: "ListingTraits",
                        principalColumn: "ListingId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "PhotoSteps",
                schema: "ai",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PhotoId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ChainKey = table.Column<byte[]>(type: "binary(32)", nullable: false),
                    PromptVersion = table.Column<string>(type: "varchar(32)", unicode: false, maxLength: 32, nullable: false),
                    ModelId = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                    Mode = table.Column<byte>(type: "tinyint", nullable: false),
                    Outcome = table.Column<byte>(type: "tinyint", nullable: false),
                    SameAnimal = table.Column<byte>(type: "tinyint", nullable: false),
                    SameAnimalConfidence = table.Column<double>(type: "float", nullable: false),
                    ResultJson = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false),
                    InputTokens = table.Column<int>(type: "int", nullable: false),
                    OutputTokens = table.Column<int>(type: "int", nullable: false),
                    CacheReadTokens = table.Column<int>(type: "int", nullable: false),
                    CacheWriteTokens = table.Column<int>(type: "int", nullable: false),
                    CostMicroUsd = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PhotoSteps", x => x.Id);
                    table.CheckConstraint("CK_PhotoSteps_Mode", "[Mode] IN (1, 2)");
                    table.CheckConstraint("CK_PhotoSteps_Outcome", "[Outcome] BETWEEN 1 AND 4");
                    table.CheckConstraint("CK_PhotoSteps_SameAnimal", "[SameAnimal] BETWEEN 0 AND 4");
                    table.ForeignKey(
                        name: "FK_PhotoSteps_Photos_PhotoId",
                        column: x => x.PhotoId,
                        principalSchema: "ai",
                        principalTable: "Photos",
                        principalColumn: "PhotoId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Listings_AuthorRef",
                schema: "ai",
                table: "Listings",
                column: "AuthorRef");

            migrationBuilder.CreateIndex(
                name: "IX_Listings_Match",
                schema: "ai",
                table: "Listings",
                columns: new[] { "Species", "ListingType", "OccurredOn" },
                filter: "[Status] = 1")
                .Annotation("SqlServer:Include", new[] { "Location" });

            migrationBuilder.CreateIndex(
                name: "IX_Listings_PurgeAfter",
                schema: "ai",
                table: "Listings",
                column: "PurgeAfter",
                filter: "[PurgeAfter] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Photos_Deferred",
                schema: "ai",
                table: "Photos",
                column: "DeferredUntil",
                filter: "[State] IN (2, 3)");

            migrationBuilder.CreateIndex(
                name: "IX_Photos_ListingId_Position",
                schema: "ai",
                table: "Photos",
                columns: new[] { "ListingId", "Position" });

            migrationBuilder.CreateIndex(
                name: "IX_PhotoSteps_CreatedAt",
                schema: "ai",
                table: "PhotoSteps",
                column: "CreatedAt")
                .Annotation("SqlServer:Include", new[] { "PhotoId" });

            migrationBuilder.CreateIndex(
                name: "UX_PhotoSteps_PhotoId_ChainKey_PromptVersion_ModelId",
                schema: "ai",
                table: "PhotoSteps",
                columns: new[] { "PhotoId", "ChainKey", "PromptVersion", "ModelId" },
                unique: true);

            // EF Core cannot create spatial indexes. The matching query filters by distance from the (public) point.
            migrationBuilder.Sql(
                "CREATE SPATIAL INDEX SIX_Listings_Location ON ai.Listings(Location) USING GEOGRAPHY_AUTO_GRID;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The spatial index goes first: it depends on the table that the next operations drop.
            migrationBuilder.Sql("DROP INDEX SIX_Listings_Location ON ai.Listings;");

            migrationBuilder.DropTable(
                name: "DailyUsage",
                schema: "ai");

            migrationBuilder.DropTable(
                name: "ListingEmbeddings",
                schema: "ai");

            migrationBuilder.DropTable(
                name: "ListingTraitColours",
                schema: "ai");

            migrationBuilder.DropTable(
                name: "ListingWork",
                schema: "ai");

            migrationBuilder.DropTable(
                name: "PhotoSteps",
                schema: "ai");

            migrationBuilder.DropTable(
                name: "ListingTraits",
                schema: "ai");

            migrationBuilder.DropTable(
                name: "Photos",
                schema: "ai");

            migrationBuilder.DropTable(
                name: "Listings",
                schema: "ai");
        }
    }
}
