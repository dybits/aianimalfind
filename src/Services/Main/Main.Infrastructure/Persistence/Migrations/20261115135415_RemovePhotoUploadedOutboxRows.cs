using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Main.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// FEAT-007 (ADR-0016): the <c>PhotoUploadedV1</c> event is gone and nothing ever consumed it. The pending rows hold exact
    /// points that would never be used, so they are deleted. Data only: no schema change (the outbox table now carries
    /// <c>ListingStateChangedV1</c> rows). Scaffolded after the later migrations, as planned when the AI branch was merged.
    /// </summary>
    public partial class RemovePhotoUploadedOutboxRows : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DELETE FROM [main].[OutboxMessages] WHERE [Type] = N'PhotoUploadedV1';");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Intentionally empty: the deleted rows cannot be restored, and nothing needs them (they were never consumed).
        }
    }
}
