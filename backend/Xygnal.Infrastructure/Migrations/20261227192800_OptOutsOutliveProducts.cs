using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Xygnal.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class OptOutsOutliveProducts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_EmailSuppressions_Products_WorkspaceId_ProductId",
                table: "EmailSuppressions");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddForeignKey(
                name: "FK_EmailSuppressions_Products_WorkspaceId_ProductId",
                table: "EmailSuppressions",
                columns: new[] { "WorkspaceId", "ProductId" },
                principalTable: "Products",
                principalColumns: new[] { "WorkspaceId", "Id" },
                onDelete: ReferentialAction.Cascade);
        }
    }
}
