using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Infrastructure.Migrations
{
    /// <summary>
    /// Each date's fleet, kept by the rollup job (ADR 15, ADR 17): <c>fleet_days</c>, and the dates out of date,
    /// <c>fleet_dirty_days</c>. Every date that already has rollups is marked, so the job's next run works them all out.
    /// </summary>
    public partial class AddFleetDays : Migration
    {
        /// <summary>Marks every date that has rollups, for the rollup job to work out (run again in MigrationSqlTests).</summary>
        public const string MarkEveryDateSql =
            "INSERT INTO fleet_dirty_days (day) SELECT DISTINCT day FROM energy_production ON CONFLICT DO NOTHING;";

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "fleet_days",
                columns: table => new
                {
                    day = table.Column<DateOnly>(type: "date", nullable: false),
                    median_ratio = table.Column<decimal>(type: "numeric", nullable: true),
                    reporting = table.Column<int>(type: "integer", nullable: false),
                    running = table.Column<int>(type: "integer", nullable: false),
                    needs_a_look = table.Column<int>(type: "integer", nullable: false),
                    computed_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_fleet_days", x => x.day);
                });

            migrationBuilder.CreateTable(
                name: "fleet_dirty_days",
                columns: table => new
                {
                    day = table.Column<DateOnly>(type: "date", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_fleet_dirty_days", x => x.day);
                });

            // The dates already rolled up, for the job's next run: nothing is computed here
            migrationBuilder.Sql(MarkEveryDateSql);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "fleet_days");

            migrationBuilder.DropTable(
                name: "fleet_dirty_days");
        }
    }
}
