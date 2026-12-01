using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OfflinePhotoManager.Api.Migrations
{
    /// <inheritdoc />
    public partial class PhotoQualityAnalysis : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "QualityAnalysisJobs",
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
                    FoundCount = table.Column<int>(type: "INTEGER", nullable: false),
                    FailedCount = table.Column<int>(type: "INTEGER", nullable: false),
                    ErrorMessage = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_QualityAnalysisJobs", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "QualityIssues",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    AnalysisJobId = table.Column<Guid>(type: "TEXT", nullable: false),
                    LibraryRoot = table.Column<string>(type: "TEXT", nullable: false),
                    MediaItemId = table.Column<Guid>(type: "TEXT", nullable: false),
                    IssueType = table.Column<string>(type: "TEXT", nullable: false),
                    MetricValue = table.Column<double>(type: "REAL", nullable: false),
                    CreatedUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_QualityIssues", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_QualityAnalysisJobs_LibraryRoot_CreatedUtc",
                table: "QualityAnalysisJobs",
                columns: new[] { "LibraryRoot", "CreatedUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_QualityIssues_AnalysisJobId_IssueType",
                table: "QualityIssues",
                columns: new[] { "AnalysisJobId", "IssueType" });

            migrationBuilder.CreateIndex(
                name: "IX_QualityIssues_AnalysisJobId_MediaItemId",
                table: "QualityIssues",
                columns: new[] { "AnalysisJobId", "MediaItemId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "QualityAnalysisJobs");

            migrationBuilder.DropTable(
                name: "QualityIssues");
        }
    }
}
