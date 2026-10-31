using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Auth.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddDeletionConfirmations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "DeletionConfirmations",
                schema: "auth",
                columns: table => new
                {
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Email = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    MessageId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ErasureCompletedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    NextAttemptAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    DeleteBy = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Attempts = table.Column<int>(type: "int", nullable: false, defaultValue: 0),
                    LockedUntil = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    LastFailure = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DeletionConfirmations", x => x.UserId);
                    table.CheckConstraint("CK_DeletionConfirmations_Attempts", "[Attempts] >= 0");
                    table.CheckConstraint("CK_DeletionConfirmations_DeleteBy", "[ErasureCompletedAt] IS NULL OR [DeleteBy] <= DATEADD(hour, 24, [ErasureCompletedAt])");
                    table.CheckConstraint("CK_DeletionConfirmations_Due", "([ErasureCompletedAt] IS NULL AND [NextAttemptAt] IS NULL) OR ([ErasureCompletedAt] IS NOT NULL AND [NextAttemptAt] IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_DeletionConfirmations_UserErasures_UserId",
                        column: x => x.UserId,
                        principalSchema: "auth",
                        principalTable: "UserErasures",
                        principalColumn: "UserId");
                });

            migrationBuilder.CreateIndex(
                name: "IX_DeletionConfirmations_DeleteBy",
                schema: "auth",
                table: "DeletionConfirmations",
                column: "DeleteBy");

            migrationBuilder.CreateIndex(
                name: "IX_DeletionConfirmations_NextAttemptAt",
                schema: "auth",
                table: "DeletionConfirmations",
                column: "NextAttemptAt",
                filter: "[NextAttemptAt] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "UX_DeletionConfirmations_MessageId",
                schema: "auth",
                table: "DeletionConfirmations",
                column: "MessageId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "DeletionConfirmations",
                schema: "auth");
        }
    }
}
