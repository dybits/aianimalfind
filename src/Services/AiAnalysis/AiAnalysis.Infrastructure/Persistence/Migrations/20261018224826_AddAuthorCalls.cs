using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AiAnalysis.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddAuthorCalls : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_PhotoSteps_CreatedAt",
                schema: "ai",
                table: "PhotoSteps");

            migrationBuilder.CreateTable(
                name: "AuthorCalls",
                schema: "ai",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    AuthorRef = table.Column<byte[]>(type: "binary(32)", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AuthorCalls", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AuthorCalls_AuthorRef_CreatedAt",
                schema: "ai",
                table: "AuthorCalls",
                columns: new[] { "AuthorRef", "CreatedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AuthorCalls",
                schema: "ai");

            migrationBuilder.CreateIndex(
                name: "IX_PhotoSteps_CreatedAt",
                schema: "ai",
                table: "PhotoSteps",
                column: "CreatedAt")
                .Annotation("SqlServer:Include", new[] { "PhotoId" });
        }
    }
}
