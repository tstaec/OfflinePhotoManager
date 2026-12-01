using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OfflinePhotoManager.Api.Migrations
{
    /// <inheritdoc />
    public partial class IncrementalScanVerification : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "ForceFullVerification",
                table: "IndexJobs",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "SkippedCount",
                table: "IndexJobs",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ForceFullVerification",
                table: "IndexJobs");

            migrationBuilder.DropColumn(
                name: "SkippedCount",
                table: "IndexJobs");
        }
    }
}
