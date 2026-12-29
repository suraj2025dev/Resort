using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GodValley.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class StaffExperienceAndEducation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Education",
                table: "StaffMembers",
                type: "jsonb",
                nullable: false,
                defaultValueSql: "'[]'::jsonb");

            migrationBuilder.AddColumn<string>(
                name: "Experience",
                table: "StaffMembers",
                type: "jsonb",
                nullable: false,
                defaultValueSql: "'[]'::jsonb");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Education",
                table: "StaffMembers");

            migrationBuilder.DropColumn(
                name: "Experience",
                table: "StaffMembers");
        }
    }
}
