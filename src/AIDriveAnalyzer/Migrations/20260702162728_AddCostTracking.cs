using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AIDriveAnalyzer.Migrations
{
    /// <inheritdoc />
    public partial class AddCostTracking : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<double>(
                name: "AudioSeconds",
                table: "AnalyzedFiles",
                type: "double precision",
                nullable: false,
                defaultValue: 0.0);

            migrationBuilder.AddColumn<decimal>(
                name: "CostUsd",
                table: "AnalyzedFiles",
                type: "numeric(18,6)",
                precision: 18,
                scale: 6,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<int>(
                name: "InputTokens",
                table: "AnalyzedFiles",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "OutputTokens",
                table: "AnalyzedFiles",
                type: "integer",
                nullable: false,
                defaultValue: 0);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AudioSeconds",
                table: "AnalyzedFiles");

            migrationBuilder.DropColumn(
                name: "CostUsd",
                table: "AnalyzedFiles");

            migrationBuilder.DropColumn(
                name: "InputTokens",
                table: "AnalyzedFiles");

            migrationBuilder.DropColumn(
                name: "OutputTokens",
                table: "AnalyzedFiles");
        }
    }
}
