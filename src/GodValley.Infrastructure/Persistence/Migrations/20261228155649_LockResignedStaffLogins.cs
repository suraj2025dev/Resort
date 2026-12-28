using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GodValley.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class LockResignedStaffLogins : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Staff set to Resigned (4) before resigning locked the login. Administrators are left to do by hand, so this can
            // never lock out the only one.
            migrationBuilder.Sql("""
                UPDATE "AspNetUsers" u
                SET "LockoutEnabled" = true, "LockoutEnd" = 'infinity', "SecurityStamp" = upper(replace(gen_random_uuid()::text, '-', ''))
                FROM "StaffMembers" s
                WHERE s."UserId" = u."Id" AND s."EmploymentStatus" = 4
                  AND NOT EXISTS (SELECT 1 FROM "AspNetUserRoles" ur JOIN "AspNetRoles" r ON r."Id" = ur."RoleId"
                                  WHERE ur."UserId" = u."Id" AND r."Name" = 'Admin');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {

        }
    }
}
