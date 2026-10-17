using System;
using Microsoft.EntityFrameworkCore.Migrations;
using NetTopologySuite.Geometries;

#nullable disable

namespace Main.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InitialMainSchema : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "main");

            migrationBuilder.CreateTable(
                name: "Authors",
                schema: "main",
                columns: table => new
                {
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Email = table.Column<string>(type: "nvarchar(254)", maxLength: 254, nullable: false),
                    FirstSeenAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Authors", x => x.UserId);
                });

            migrationBuilder.CreateTable(
                name: "OutboxMessages",
                schema: "main",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    MessageId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Type = table.Column<string>(type: "varchar(100)", unicode: false, maxLength: 100, nullable: false),
                    Payload = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    OccurredAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    DispatchedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    Attempts = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OutboxMessages", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Listings",
                schema: "main",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AuthorId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Type = table.Column<byte>(type: "tinyint", nullable: false),
                    Species = table.Column<byte>(type: "tinyint", nullable: false),
                    Status = table.Column<byte>(type: "tinyint", nullable: false),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                    DeletedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    Title = table.Column<string>(type: "nvarchar(140)", maxLength: 140, nullable: false),
                    AreaText = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Location = table.Column<Point>(type: "geography", nullable: false),
                    PublicLocation = table.Column<Point>(type: "geography", nullable: false),
                    RadiusMetres = table.Column<int>(type: "int", nullable: false),
                    OccurredOn = table.Column<DateOnly>(type: "date", nullable: false),
                    Description = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: false),
                    Breed = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: true),
                    Colour = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Size = table.Column<byte>(type: "tinyint", nullable: true),
                    Collar = table.Column<byte>(type: "tinyint", nullable: false),
                    ChipNumber = table.Column<string>(type: "nvarchar(23)", maxLength: 23, nullable: true),
                    SightingOnly = table.Column<bool>(type: "bit", nullable: false),
                    ShowEmail = table.Column<bool>(type: "bit", nullable: false),
                    ContactPhone = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: true),
                    CloseReason = table.Column<byte>(type: "tinyint", nullable: true),
                    ClosedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    RemovalReason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    RemovedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Listings", x => x.Id);
                    table.CheckConstraint("CK_Listings_CloseReason", "[CloseReason] IS NULL OR [CloseReason] IN (1, 2, 3, 4)");
                    table.CheckConstraint("CK_Listings_Collar", "[Collar] IN (1, 2, 3)");
                    table.CheckConstraint("CK_Listings_ContactPhone", "[ContactPhone] IS NULL OR LEN([ContactPhone]) BETWEEN 7 AND 16");
                    table.CheckConstraint("CK_Listings_RadiusMetres", "[RadiusMetres] BETWEEN 50 AND 10000");
                    table.CheckConstraint("CK_Listings_SightingOnly", "[SightingOnly] = 0 OR [Type] = 2");
                    table.CheckConstraint("CK_Listings_Size", "[Size] IS NULL OR [Size] IN (1, 2, 3)");
                    table.CheckConstraint("CK_Listings_Species", "[Species] IN (1, 2, 3, 4)");
                    table.CheckConstraint("CK_Listings_Status", "[Status] IN (1, 2, 3)");
                    table.CheckConstraint("CK_Listings_Type", "[Type] IN (1, 2)");
                    table.ForeignKey(
                        name: "FK_Listings_Authors_AuthorId",
                        column: x => x.AuthorId,
                        principalSchema: "main",
                        principalTable: "Authors",
                        principalColumn: "UserId");
                });

            migrationBuilder.CreateTable(
                name: "ListingPhotos",
                schema: "main",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ListingId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Position = table.Column<byte>(type: "tinyint", nullable: false),
                    Width = table.Column<int>(type: "int", nullable: false),
                    Height = table.Column<int>(type: "int", nullable: false),
                    FullBytes = table.Column<int>(type: "int", nullable: false),
                    ThumbBytes = table.Column<int>(type: "int", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ListingPhotos", x => x.Id);
                    table.CheckConstraint("CK_ListingPhotos_Position", "[Position] BETWEEN 0 AND 4");
                    table.ForeignKey(
                        name: "FK_ListingPhotos_Listings_ListingId",
                        column: x => x.ListingId,
                        principalSchema: "main",
                        principalTable: "Listings",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ListingPhotos_ListingId_Position",
                schema: "main",
                table: "ListingPhotos",
                columns: new[] { "ListingId", "Position" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Listings_AuthorId_CreatedAt",
                schema: "main",
                table: "Listings",
                columns: new[] { "AuthorId", "CreatedAt" })
                .Annotation("SqlServer:Include", new[] { "Status", "IsDeleted" });

            migrationBuilder.CreateIndex(
                name: "IX_Listings_Public_CreatedAt",
                schema: "main",
                table: "Listings",
                columns: new[] { "CreatedAt", "Id" },
                descending: new[] { true, false },
                filter: "[Status] = 1 AND [IsDeleted] = 0")
                .Annotation("SqlServer:Include", new[] { "Type", "Species", "OccurredOn", "AreaText", "Title", "SightingOnly" });

            migrationBuilder.CreateIndex(
                name: "IX_Listings_Public_Type_Species_OccurredOn",
                schema: "main",
                table: "Listings",
                columns: new[] { "Type", "Species", "OccurredOn" },
                filter: "[Status] = 1 AND [IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_OutboxMessages_Pending",
                schema: "main",
                table: "OutboxMessages",
                column: "OccurredAt",
                filter: "[DispatchedAt] IS NULL");

            migrationBuilder.CreateIndex(
                name: "UX_OutboxMessages_MessageId",
                schema: "main",
                table: "OutboxMessages",
                column: "MessageId",
                unique: true);

            // EF Core cannot create spatial indexes. Public distance queries use only the public point (ADR-0015), so only it is indexed.
            migrationBuilder.Sql(
                "CREATE SPATIAL INDEX SIX_Listings_PublicLocation ON main.Listings(PublicLocation) USING GEOGRAPHY_AUTO_GRID;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The spatial index goes first: it depends on the table that the next operations drop.
            migrationBuilder.Sql("DROP INDEX SIX_Listings_PublicLocation ON main.Listings;");

            migrationBuilder.DropTable(
                name: "ListingPhotos",
                schema: "main");

            migrationBuilder.DropTable(
                name: "OutboxMessages",
                schema: "main");

            migrationBuilder.DropTable(
                name: "Listings",
                schema: "main");

            migrationBuilder.DropTable(
                name: "Authors",
                schema: "main");
        }
    }
}
