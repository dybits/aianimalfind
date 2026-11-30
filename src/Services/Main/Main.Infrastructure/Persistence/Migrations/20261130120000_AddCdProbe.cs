using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Main.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// FEAT-024 check M4, part 1 (throw-away probe, Gate 2 Q3 a): an empty table that no code uses. Expand only, so the pipeline must apply it without
    /// the schema approval. Not part of the model on purpose (written by hand, no designer, snapshot unchanged), so "model change without a migration"
    /// stays false. The follow-up migration <c>DropCdProbe</c> removes it again and must stop at the schema gate.
    /// </summary>
    [DbContext(typeof(MainDbContext))]
    [Migration("20261130120000_AddCdProbe")]
    public partial class AddCdProbe : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CdProbe",
                schema: "main",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false),
                },
                constraints: table => table.PrimaryKey("PK_CdProbe", x => x.Id));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(name: "CdProbe", schema: "main");
        }
    }
}
