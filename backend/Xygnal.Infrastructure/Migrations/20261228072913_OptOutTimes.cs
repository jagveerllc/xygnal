using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Xygnal.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class OptOutTimes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "At",
                table: "EmailSuppressions",
                type: "timestamp with time zone",
                nullable: false,
                defaultValueSql: "now()");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "At",
                table: "EmailSuppressions");
        }
    }
}
