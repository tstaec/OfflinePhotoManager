using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OfflinePhotoManager.Api.Migrations
{
    /// <inheritdoc />
    public partial class PhotoReorganization : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ReorganizationAssignments",
                columns: table => new
                {
                    PlanId = table.Column<Guid>(type: "TEXT", nullable: false),
                    MediaItemId = table.Column<Guid>(type: "TEXT", nullable: false),
                    FolderPath = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ReorganizationAssignments", x => new { x.PlanId, x.MediaItemId });
                });

            migrationBuilder.CreateTable(
                name: "ReorganizationCopyJobItems",
                columns: table => new
                {
                    JobId = table.Column<Guid>(type: "TEXT", nullable: false),
                    MediaItemId = table.Column<Guid>(type: "TEXT", nullable: false),
                    SourceRelativePath = table.Column<string>(type: "TEXT", nullable: false),
                    DestinationRelativePath = table.Column<string>(type: "TEXT", nullable: false),
                    SourceFileSize = table.Column<long>(type: "INTEGER", nullable: false),
                    SourceLastModifiedUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    Status = table.Column<string>(type: "TEXT", nullable: false),
                    ErrorMessage = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ReorganizationCopyJobItems", x => new { x.JobId, x.MediaItemId });
                });

            migrationBuilder.CreateTable(
                name: "ReorganizationCopyJobs",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    PlanId = table.Column<Guid>(type: "TEXT", nullable: false),
                    LibraryRoot = table.Column<string>(type: "TEXT", nullable: false),
                    TargetRoot = table.Column<string>(type: "TEXT", nullable: false),
                    Status = table.Column<string>(type: "TEXT", nullable: false),
                    CreatedUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    StartedUtc = table.Column<DateTime>(type: "TEXT", nullable: true),
                    CompletedUtc = table.Column<DateTime>(type: "TEXT", nullable: true),
                    TotalCount = table.Column<int>(type: "INTEGER", nullable: false),
                    ProcessedCount = table.Column<int>(type: "INTEGER", nullable: false),
                    CopiedCount = table.Column<int>(type: "INTEGER", nullable: false),
                    FailedCount = table.Column<int>(type: "INTEGER", nullable: false),
                    ErrorMessage = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ReorganizationCopyJobs", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ReorganizationFolders",
                columns: table => new
                {
                    PlanId = table.Column<Guid>(type: "TEXT", nullable: false),
                    RelativePath = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ReorganizationFolders", x => new { x.PlanId, x.RelativePath });
                });

            migrationBuilder.CreateTable(
                name: "ReorganizationPlans",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    LibraryRoot = table.Column<string>(type: "TEXT", nullable: false),
                    TargetRoot = table.Column<string>(type: "TEXT", nullable: false),
                    CreatedUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ReorganizationPlans", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ReorganizationAssignments_PlanId_FolderPath",
                table: "ReorganizationAssignments",
                columns: new[] { "PlanId", "FolderPath" });

            migrationBuilder.CreateIndex(
                name: "IX_ReorganizationCopyJobItems_JobId_Status",
                table: "ReorganizationCopyJobItems",
                columns: new[] { "JobId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_ReorganizationCopyJobs_PlanId_CreatedUtc",
                table: "ReorganizationCopyJobs",
                columns: new[] { "PlanId", "CreatedUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_ReorganizationPlans_LibraryRoot",
                table: "ReorganizationPlans",
                column: "LibraryRoot",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ReorganizationAssignments");

            migrationBuilder.DropTable(
                name: "ReorganizationCopyJobItems");

            migrationBuilder.DropTable(
                name: "ReorganizationCopyJobs");

            migrationBuilder.DropTable(
                name: "ReorganizationFolders");

            migrationBuilder.DropTable(
                name: "ReorganizationPlans");
        }
    }
}
