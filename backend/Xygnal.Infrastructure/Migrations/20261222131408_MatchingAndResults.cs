using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Xygnal.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class MatchingAndResults : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "DataProtectionKeys");

            migrationBuilder.DropTable(
                name: "ResearchQuestions");

            migrationBuilder.DropColumn(
                name: "Owner",
                table: "WorkItems");

            migrationBuilder.DropColumn(
                name: "Owner",
                table: "Contacts");

            migrationBuilder.DropColumn(
                name: "ProtectedSecret",
                table: "ChannelGrants");

            migrationBuilder.RenameColumn(
                name: "AssignedTo",
                table: "WorkItems",
                newName: "OwnerId");

            migrationBuilder.DropColumn(
                name: "Owner",
                table: "Opportunities");

            migrationBuilder.AddColumn<string>(
                name: "Kind",
                table: "Opportunities",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Minutes",
                table: "WorkItems",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "Kind",
                table: "Views",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Kit",
                table: "Products",
                type: "text",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "MatchAfter",
                table: "Products",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "MatchProblem",
                table: "Products",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Rule",
                table: "Products",
                type: "text",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<bool>(
                name: "WordsOnly",
                table: "Products",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "Fit",
                table: "Opportunities",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "FitReason",
                table: "Opportunities",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "FoundAt",
                table: "Opportunities",
                type: "timestamp with time zone",
                nullable: false,
                defaultValue: new DateTimeOffset(new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)));

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "JudgedAt",
                table: "Opportunities",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "OwnerId",
                table: "Opportunities",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "Unjudged",
                table: "Opportunities",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "CreatedAt",
                table: "ManualOutcomes",
                type: "timestamp with time zone",
                nullable: false,
                defaultValue: new DateTimeOffset(new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)));

            migrationBuilder.AddColumn<string>(
                name: "Note",
                table: "ManualOutcomes",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ReplacedAt",
                table: "ManualOutcomes",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ReplacedBy",
                table: "ManualOutcomes",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "OpportunityId",
                table: "Contacts",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "OwnerId",
                table: "Contacts",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "LaunchOn",
                table: "Campaigns",
                type: "date",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "AiRequests",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    WorkspaceId = table.Column<Guid>(type: "uuid", nullable: false),
                    At = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AiRequests", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AiRequests_Workspaces_WorkspaceId",
                        column: x => x.WorkspaceId,
                        principalTable: "Workspaces",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "CalendarLinks",
                columns: table => new
                {
                    WorkspaceId = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    Hash = table.Column<string>(type: "text", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CalendarLinks", x => new { x.WorkspaceId, x.UserId });
                    table.ForeignKey(
                        name: "FK_CalendarLinks_Memberships_WorkspaceId_UserId",
                        columns: x => new { x.WorkspaceId, x.UserId },
                        principalTable: "Memberships",
                        principalColumns: new[] { "WorkspaceId", "UserId" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_CalendarLinks_Workspaces_WorkspaceId",
                        column: x => x.WorkspaceId,
                        principalTable: "Workspaces",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "OutsideAccounts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OwnerId = table.Column<Guid>(type: "uuid", nullable: false),
                    Provider = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    ExternalId = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Details = table.Column<string>(type: "text", nullable: true),
                    Scopes = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    SignedIn = table.Column<bool>(type: "boolean", nullable: false),
                    ConnectedBy = table.Column<Guid>(type: "uuid", nullable: false),
                    ConnectedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ExpiresAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    RefusedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    Token = table.Column<string>(type: "text", nullable: true),
                    RefreshToken = table.Column<string>(type: "text", nullable: true),
                    RefreshedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    RefreshingUntil = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OutsideAccounts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_OutsideAccounts_ChannelGrants_OwnerId",
                        column: x => x.OwnerId,
                        principalTable: "ChannelGrants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Opportunities_WorkspaceId_JudgedAt",
                table: "Opportunities",
                columns: new[] { "WorkspaceId", "JudgedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_Opportunities_WorkspaceId_ProductId_UpdatedAt",
                table: "Opportunities",
                columns: new[] { "WorkspaceId", "ProductId", "UpdatedAt" },
                filter: "\"Unjudged\"");

            migrationBuilder.CreateIndex(
                name: "IX_Contacts_WorkspaceId_ProductId_OpportunityId",
                table: "Contacts",
                columns: new[] { "WorkspaceId", "ProductId", "OpportunityId" });

            migrationBuilder.CreateIndex(
                name: "IX_AiRequests_WorkspaceId_At",
                table: "AiRequests",
                columns: new[] { "WorkspaceId", "At" });

            migrationBuilder.CreateIndex(
                name: "IX_CalendarLinks_Hash",
                table: "CalendarLinks",
                column: "Hash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_OutsideAccounts_OwnerId_Provider_ExternalId",
                table: "OutsideAccounts",
                columns: new[] { "OwnerId", "Provider", "ExternalId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_OutsideAccounts_Provider_ExternalId",
                table: "OutsideAccounts",
                columns: new[] { "Provider", "ExternalId" });

            migrationBuilder.AddForeignKey(
                name: "FK_Contacts_Opportunities_WorkspaceId_ProductId_OpportunityId",
                table: "Contacts",
                columns: new[] { "WorkspaceId", "ProductId", "OpportunityId" },
                principalTable: "Opportunities",
                principalColumns: new[] { "WorkspaceId", "ProductId", "Id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Contacts_Opportunities_WorkspaceId_ProductId_OpportunityId",
                table: "Contacts");

            migrationBuilder.DropTable(
                name: "AiRequests");

            migrationBuilder.DropTable(
                name: "CalendarLinks");

            migrationBuilder.DropTable(
                name: "OutsideAccounts");

            migrationBuilder.DropIndex(
                name: "IX_Opportunities_WorkspaceId_JudgedAt",
                table: "Opportunities");

            migrationBuilder.DropIndex(
                name: "IX_Opportunities_WorkspaceId_ProductId_UpdatedAt",
                table: "Opportunities");

            migrationBuilder.DropIndex(
                name: "IX_Contacts_WorkspaceId_ProductId_OpportunityId",
                table: "Contacts");

            migrationBuilder.DropColumn(
                name: "Minutes",
                table: "WorkItems");

            migrationBuilder.DropColumn(
                name: "Kind",
                table: "Views");

            migrationBuilder.DropColumn(
                name: "Kit",
                table: "Products");

            migrationBuilder.DropColumn(
                name: "MatchAfter",
                table: "Products");

            migrationBuilder.DropColumn(
                name: "MatchProblem",
                table: "Products");

            migrationBuilder.DropColumn(
                name: "Rule",
                table: "Products");

            migrationBuilder.DropColumn(
                name: "WordsOnly",
                table: "Products");

            migrationBuilder.DropColumn(
                name: "Fit",
                table: "Opportunities");

            migrationBuilder.DropColumn(
                name: "FitReason",
                table: "Opportunities");

            migrationBuilder.DropColumn(
                name: "FoundAt",
                table: "Opportunities");

            migrationBuilder.DropColumn(
                name: "JudgedAt",
                table: "Opportunities");

            migrationBuilder.DropColumn(
                name: "OwnerId",
                table: "Opportunities");

            migrationBuilder.DropColumn(
                name: "Unjudged",
                table: "Opportunities");

            migrationBuilder.DropColumn(
                name: "CreatedAt",
                table: "ManualOutcomes");

            migrationBuilder.DropColumn(
                name: "Note",
                table: "ManualOutcomes");

            migrationBuilder.DropColumn(
                name: "ReplacedAt",
                table: "ManualOutcomes");

            migrationBuilder.DropColumn(
                name: "ReplacedBy",
                table: "ManualOutcomes");

            migrationBuilder.DropColumn(
                name: "OpportunityId",
                table: "Contacts");

            migrationBuilder.DropColumn(
                name: "OwnerId",
                table: "Contacts");

            migrationBuilder.DropColumn(
                name: "LaunchOn",
                table: "Campaigns");

            migrationBuilder.RenameColumn(
                name: "OwnerId",
                table: "WorkItems",
                newName: "AssignedTo");

            migrationBuilder.DropColumn(
                name: "Kind",
                table: "Opportunities");

            migrationBuilder.AddColumn<string>(
                name: "Owner",
                table: "Opportunities",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Owner",
                table: "WorkItems",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Owner",
                table: "Contacts",
                type: "text",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "ProtectedSecret",
                table: "ChannelGrants",
                type: "text",
                nullable: false,
                defaultValue: "");

            migrationBuilder.CreateTable(
                name: "DataProtectionKeys",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    FriendlyName = table.Column<string>(type: "text", nullable: true),
                    Xml = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DataProtectionKeys", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ResearchQuestions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    At = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    EndedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    WorkspaceId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ResearchQuestions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ResearchQuestions_Workspaces_WorkspaceId",
                        column: x => x.WorkspaceId,
                        principalTable: "Workspaces",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ResearchQuestions_WorkspaceId_At",
                table: "ResearchQuestions",
                columns: new[] { "WorkspaceId", "At" });
        }
    }
}
