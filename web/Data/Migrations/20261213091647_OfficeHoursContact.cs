using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace IskoCheck.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class OfficeHoursContact : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ServiceDays",
                table: "SystemSettings",
                type: "character varying(40)",
                maxLength: 40,
                nullable: false,
                defaultValue: "Tue–Sat");

            migrationBuilder.AddColumn<string>(
                name: "ContactNumber",
                table: "Offices",
                type: "character varying(80)",
                maxLength: 80,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Hours",
                table: "Offices",
                type: "character varying(120)",
                maxLength: 120,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ServiceDays",
                table: "SystemSettings");

            migrationBuilder.DropColumn(
                name: "ContactNumber",
                table: "Offices");

            migrationBuilder.DropColumn(
                name: "Hours",
                table: "Offices");
        }
    }
}
