using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Xygnal.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class WhenActionsWereDone : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "DoneAt",
                table: "WorkItems",
                type: "timestamp with time zone",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "DoneAt",
                table: "WorkItems");
        }
    }
}
