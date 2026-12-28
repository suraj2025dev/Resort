using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GodValley.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ExtraStaffAccess : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<List<string>>(
                name: "ExtraPermissions",
                table: "StaffMembers",
                type: "text[]",
                nullable: false,
                // Existing staff start without extra access.
                defaultValueSql: "'{}'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ExtraPermissions",
                table: "StaffMembers");
        }
    }
}
