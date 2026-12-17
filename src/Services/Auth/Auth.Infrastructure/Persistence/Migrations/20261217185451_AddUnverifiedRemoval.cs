using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Auth.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddUnverifiedRemoval : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "RemovalDueAt",
                schema: "auth",
                table: "Users",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "RemovalKept",
                schema: "auth",
                table: "Users",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<byte>(
                name: "Origin",
                schema: "auth",
                table: "UserErasures",
                type: "tinyint",
                nullable: false,
                defaultValue: (byte)0);

            migrationBuilder.CreateTable(
                name: "UnverifiedRemovalState",
                schema: "auth",
                columns: table => new
                {
                    Id = table.Column<byte>(type: "tinyint", nullable: false),
                    LastRunAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    NextRunAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_UnverifiedRemovalState", x => x.Id);
                    table.CheckConstraint("CK_UnverifiedRemovalState_Singleton", "[Id] = 1");
                });

            migrationBuilder.InsertData(
                schema: "auth",
                table: "UnverifiedRemovalState",
                columns: new[] { "Id", "LastRunAt", "NextRunAt" },
                values: new object[] { (byte)1, null, null });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "UnverifiedRemovalState",
                schema: "auth");

            migrationBuilder.DropColumn(
                name: "RemovalDueAt",
                schema: "auth",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "RemovalKept",
                schema: "auth",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "Origin",
                schema: "auth",
                table: "UserErasures");
        }
    }
}
