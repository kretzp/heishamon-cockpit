using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Cockpit.Infrastructure.Persistence.Migrations;

// Operator evidence is managed SQL, outside the measurement EF model.
[DbContext(typeof(HistoryDb))]
[Migration("20261211180000_ConfirmedPowerProfiles")]
public sealed class ConfirmedPowerProfilesMigration : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql(ConfirmedPowerProfiles.Schema);
    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("DROP TABLE ConfirmedPowerProfiles;");
    protected override void BuildTargetModel(ModelBuilder modelBuilder) => HistoryDb.Configure(modelBuilder);
}
