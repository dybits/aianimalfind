using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AiAnalysis.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddAuthorContext : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "AuthorBreed",
                schema: "ai",
                table: "Listings",
                type: "nvarchar(60)",
                maxLength: 60,
                nullable: true);

            migrationBuilder.AddColumn<byte>(
                name: "AuthorCollar",
                schema: "ai",
                table: "Listings",
                type: "tinyint",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AuthorColour",
                schema: "ai",
                table: "Listings",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AuthorDescription",
                schema: "ai",
                table: "Listings",
                type: "nvarchar(2000)",
                maxLength: 2000,
                nullable: true);

            migrationBuilder.AddColumn<byte>(
                name: "AuthorSize",
                schema: "ai",
                table: "Listings",
                type: "tinyint",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ContextDueAt",
                schema: "ai",
                table: "Listings",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<byte[]>(
                name: "ContextInvalidKey",
                schema: "ai",
                table: "Listings",
                type: "binary(32)",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ListingContexts",
                schema: "ai",
                columns: table => new
                {
                    ListingId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ContextKey = table.Column<byte[]>(type: "binary(32)", nullable: false),
                    PromptVersion = table.Column<string>(type: "varchar(32)", unicode: false, maxLength: 32, nullable: false),
                    ModelId = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                    Outcome = table.Column<byte>(type: "tinyint", nullable: false),
                    AuthorFacts = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: true),
                    InputTokens = table.Column<int>(type: "int", nullable: false),
                    OutputTokens = table.Column<int>(type: "int", nullable: false),
                    CacheReadTokens = table.Column<int>(type: "int", nullable: false),
                    CacheWriteTokens = table.Column<int>(type: "int", nullable: false),
                    CostMicroUsd = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ListingContexts", x => x.ListingId);
                    table.CheckConstraint("CK_ListingContexts_Facts", "([Outcome] = 1 AND [AuthorFacts] IS NOT NULL) OR ([Outcome] <> 1 AND [AuthorFacts] IS NULL)");
                    table.CheckConstraint("CK_ListingContexts_Outcome", "[Outcome] IN (1, 2, 3, 4)");
                    table.ForeignKey(
                        name: "FK_ListingContexts_Listings_ListingId",
                        column: x => x.ListingId,
                        principalSchema: "ai",
                        principalTable: "Listings",
                        principalColumn: "ListingId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Listings_ContextDueAt",
                schema: "ai",
                table: "Listings",
                column: "ContextDueAt",
                filter: "[ContextDueAt] IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Listings_AuthorCollar",
                schema: "ai",
                table: "Listings",
                sql: "[AuthorCollar] IS NULL OR [AuthorCollar] IN (1, 2)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Listings_AuthorSize",
                schema: "ai",
                table: "Listings",
                sql: "[AuthorSize] IS NULL OR [AuthorSize] IN (1, 2, 3)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ListingContexts",
                schema: "ai");

            migrationBuilder.DropIndex(
                name: "IX_Listings_ContextDueAt",
                schema: "ai",
                table: "Listings");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Listings_AuthorCollar",
                schema: "ai",
                table: "Listings");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Listings_AuthorSize",
                schema: "ai",
                table: "Listings");

            migrationBuilder.DropColumn(
                name: "AuthorBreed",
                schema: "ai",
                table: "Listings");

            migrationBuilder.DropColumn(
                name: "AuthorCollar",
                schema: "ai",
                table: "Listings");

            migrationBuilder.DropColumn(
                name: "AuthorColour",
                schema: "ai",
                table: "Listings");

            migrationBuilder.DropColumn(
                name: "AuthorDescription",
                schema: "ai",
                table: "Listings");

            migrationBuilder.DropColumn(
                name: "AuthorSize",
                schema: "ai",
                table: "Listings");

            migrationBuilder.DropColumn(
                name: "ContextDueAt",
                schema: "ai",
                table: "Listings");

            migrationBuilder.DropColumn(
                name: "ContextInvalidKey",
                schema: "ai",
                table: "Listings");
        }
    }
}
