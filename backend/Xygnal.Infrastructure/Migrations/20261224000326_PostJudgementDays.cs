using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Xygnal.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class PostJudgementDays : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "PostJudgementDays",
                columns: table => new
                {
                    WorkspaceId = table.Column<Guid>(type: "uuid", nullable: false),
                    Day = table.Column<DateOnly>(type: "date", nullable: false),
                    Count = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PostJudgementDays", x => new { x.WorkspaceId, x.Day });
                    table.ForeignKey(
                        name: "FK_PostJudgementDays_Workspaces_WorkspaceId",
                        column: x => x.WorkspaceId,
                        principalTable: "Workspaces",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            // Preserve attempts that are still visible at upgrade time.
            migrationBuilder.Sql("""
                INSERT INTO "PostJudgementDays" ("WorkspaceId", "Day", "Count")
                SELECT "WorkspaceId", (CURRENT_TIMESTAMP AT TIME ZONE 'UTC')::date, COUNT(*)::int
                FROM "Opportunities"
                WHERE "JudgedAt" >= date_trunc('day', CURRENT_TIMESTAMP, 'UTC')
                GROUP BY "WorkspaceId"
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PostJudgementDays");
        }
    }
}
