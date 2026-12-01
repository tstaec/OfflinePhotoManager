using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OfflinePhotoManager.Api.Migrations
{
    /// <inheritdoc />
    public partial class MarkedForDeletion : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "MarkedForDeletionUtc",
                table: "MediaItems",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_MediaItems_LibraryRoot_MarkedForDeletionUtc",
                table: "MediaItems",
                columns: new[] { "LibraryRoot", "MarkedForDeletionUtc" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_MediaItems_LibraryRoot_MarkedForDeletionUtc",
                table: "MediaItems");

            migrationBuilder.DropColumn(
                name: "MarkedForDeletionUtc",
                table: "MediaItems");
        }
    }
}
