using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AIDriveAnalyzer.Migrations
{
    /// <inheritdoc />
    public partial class AddRetryTracking : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "AttemptCount",
                table: "AnalyzedFiles",
                type: "integer",
                nullable: false,
                defaultValue: 0);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AttemptCount",
                table: "AnalyzedFiles");
        }
    }
}
