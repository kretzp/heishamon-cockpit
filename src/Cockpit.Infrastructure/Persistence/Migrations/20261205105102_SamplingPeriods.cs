using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cockpit.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class SamplingPeriods : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "SamplingPeriods",
                columns: table => new
                {
                    From = table.Column<long>(type: "INTEGER", nullable: false),
                    SampleSeconds = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table => table.PrimaryKey("PK_SamplingPeriods", x => x.From));
            // Legacy metadata describes every existing sample; leave those rows intact.
            migrationBuilder.Sql("INSERT INTO SamplingPeriods (\"From\", SampleSeconds) SELECT 0, SampleSeconds FROM Metadata WHERE Id=1");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(name: "SamplingPeriods");
        }
    }
}
