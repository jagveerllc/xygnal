using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Xygnal.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class WorkspaceAddressesAndPlanEnds : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "PlanEnds",
                columns: table => new
                {
                    Subject = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    At = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlanEnds", x => x.Subject);
                });

            migrationBuilder.CreateTable(
                name: "WorkspaceAddresses",
                columns: table => new
                {
                    Slug = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    WorkspaceId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Revision = table.Column<long>(type: "bigint", nullable: false),
                    Subject = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WorkspaceAddresses", x => x.Slug);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PlanEnds_At",
                table: "PlanEnds",
                column: "At");

            migrationBuilder.CreateIndex(
                name: "IX_WorkspaceAddresses_Subject",
                table: "WorkspaceAddresses",
                column: "Subject");

            migrationBuilder.CreateIndex(
                name: "IX_WorkspaceAddresses_WorkspaceId",
                table: "WorkspaceAddresses",
                column: "WorkspaceId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PlanEnds");

            migrationBuilder.DropTable(
                name: "WorkspaceAddresses");
        }
    }
}
