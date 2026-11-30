using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Main.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// FEAT-024 check M4, part 2 (throw-away probe, Gate 2 Q3 a): drops the empty table <c>main.CdProbe</c> that <c>AddCdProbe</c> created. A
    /// DropTable is destructive, so the pipeline must stop at SchemaApproval and apply this only after the maintainer approved it in the run.
    /// Written by hand with no model change, like the first probe.
    /// </summary>
    [DbContext(typeof(MainDbContext))]
    [Migration("20261130130000_DropCdProbe")]
    public partial class DropCdProbe : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(name: "CdProbe", schema: "main");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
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
    }
}
