using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OfflinePhotoManager.Api.Migrations
{
    /// <inheritdoc />
    public partial class DuplicateAnalysis : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "VisualSignature",
                table: "MediaItems",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "DuplicateAnalysisJobs",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    LibraryRoot = table.Column<string>(type: "TEXT", nullable: false),
                    Status = table.Column<string>(type: "TEXT", nullable: false),
                    CreatedUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    StartedUtc = table.Column<DateTime>(type: "TEXT", nullable: true),
                    CompletedUtc = table.Column<DateTime>(type: "TEXT", nullable: true),
                    DiscoveredCount = table.Column<int>(type: "INTEGER", nullable: false),
                    ProcessedCount = table.Column<int>(type: "INTEGER", nullable: false),
                    FailedCount = table.Column<int>(type: "INTEGER", nullable: false),
                    ErrorMessage = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DuplicateAnalysisJobs", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "DuplicateSuggestions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    AnalysisJobId = table.Column<Guid>(type: "TEXT", nullable: false),
                    LibraryRoot = table.Column<string>(type: "TEXT", nullable: false),
                    FirstMediaItemId = table.Column<Guid>(type: "TEXT", nullable: false),
                    SecondMediaItemId = table.Column<Guid>(type: "TEXT", nullable: false),
                    MatchType = table.Column<string>(type: "TEXT", nullable: false),
                    HammingDistance = table.Column<int>(type: "INTEGER", nullable: true),
                    ReviewDecision = table.Column<string>(type: "TEXT", nullable: true),
                    CreatedUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    ReviewedUtc = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DuplicateSuggestions", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_DuplicateAnalysisJobs_LibraryRoot_CreatedUtc",
                table: "DuplicateAnalysisJobs",
                columns: new[] { "LibraryRoot", "CreatedUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_DuplicateSuggestions_AnalysisJobId_FirstMediaItemId_SecondMediaItemId",
                table: "DuplicateSuggestions",
                columns: new[] { "AnalysisJobId", "FirstMediaItemId", "SecondMediaItemId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DuplicateSuggestions_AnalysisJobId_MatchType_ReviewDecision",
                table: "DuplicateSuggestions",
                columns: new[] { "AnalysisJobId", "MatchType", "ReviewDecision" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "DuplicateAnalysisJobs");

            migrationBuilder.DropTable(
                name: "DuplicateSuggestions");

            migrationBuilder.DropColumn(
                name: "VisualSignature",
                table: "MediaItems");
        }
    }
}
