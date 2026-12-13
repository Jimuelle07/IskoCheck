using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace IskoCheck.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class ReportStudentHash : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "StudentHash",
                table: "QueueReports",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_QueueReports_StudentHash_ServiceWindowId_CreatedAtUtc",
                table: "QueueReports",
                columns: new[] { "StudentHash", "ServiceWindowId", "CreatedAtUtc" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_QueueReports_StudentHash_ServiceWindowId_CreatedAtUtc",
                table: "QueueReports");

            migrationBuilder.DropColumn(
                name: "StudentHash",
                table: "QueueReports");
        }
    }
}
