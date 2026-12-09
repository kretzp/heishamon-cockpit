using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Cockpit.Infrastructure.Persistence.Migrations;

// Cache/revision infrastructure is managed SQL, outside the measurement EF model.
[DbContext(typeof(HistoryDb))]
[Migration("20261209190000_DiagnosticDayCache")]
public sealed class DiagnosticDayCache : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(DiagnosticCacheSchema.Tables);
        foreach (var sql in DiagnosticCacheSchema.Triggers(false).Values) migrationBuilder.Sql(sql);
    }
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        foreach (var name in DiagnosticCacheSchema.Triggers(true).Keys)
            migrationBuilder.Sql($"""DROP TRIGGER IF EXISTS "{name}" ;""");
        migrationBuilder.Sql("DROP TABLE DiagnosticDays; DROP TABLE DiagnosticRevisions; DROP TABLE DiagnosticDataset;");
    }
    protected override void BuildTargetModel(ModelBuilder modelBuilder) => HistoryDb.Configure(modelBuilder);
}
