using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GodValley.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class CustomerCodes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CustomerCode",
                table: "TableReservations",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CustomerCode",
                table: "Invoices",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CustomerUserId",
                table: "Invoices",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CustomerCode",
                table: "FoodOrders",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CustomerUserId",
                table: "FoodOrders",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CustomerCode",
                table: "Bookings",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CustomerCode",
                table: "AspNetUsers",
                type: "character varying(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PhoneDigits",
                table: "AspNetUsers",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true,
                computedColumnSql: "regexp_replace(\"PhoneNumber\", '[^0-9]', '', 'g')",
                stored: true);

            migrationBuilder.CreateIndex(
                name: "IX_AspNetUsers_CustomerCode",
                table: "AspNetUsers",
                column: "CustomerCode",
                unique: true);

            // Customers who registered before codes existed get theirs in the order they joined, and new ones continue from there.
            migrationBuilder.Sql("""
                WITH numbered AS (
                    SELECT u."Id", row_number() OVER (ORDER BY u."CreatedAtUtc", u."Id")::text AS n
                    FROM "AspNetUsers" u
                    WHERE EXISTS (SELECT 1 FROM "AspNetUserRoles" ur JOIN "AspNetRoles" r ON r."Id" = ur."RoleId"
                                  WHERE ur."UserId" = u."Id" AND r."NormalizedName" = 'CUSTOMER'))
                UPDATE "AspNetUsers" u SET "CustomerCode" = 'GVC' || lpad(n, greatest(6, length(n)), '0')
                FROM numbered WHERE numbered."Id" = u."Id";

                INSERT INTO code_sequences (prefix, last_value)
                SELECT 'GVC', count(*) FROM "AspNetUsers" WHERE "CustomerCode" IS NOT NULL HAVING count(*) > 0;

                UPDATE "Bookings" b SET "CustomerCode" = u."CustomerCode" FROM "AspNetUsers" u WHERE u."Id" = b."CustomerUserId";
                UPDATE "TableReservations" t SET "CustomerCode" = u."CustomerCode" FROM "AspNetUsers" u WHERE u."Id" = t."CustomerUserId";
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DELETE FROM code_sequences WHERE prefix = 'GVC';");

            migrationBuilder.DropIndex(
                name: "IX_AspNetUsers_CustomerCode",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "PhoneDigits",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "CustomerCode",
                table: "TableReservations");

            migrationBuilder.DropColumn(
                name: "CustomerCode",
                table: "Invoices");

            migrationBuilder.DropColumn(
                name: "CustomerUserId",
                table: "Invoices");

            migrationBuilder.DropColumn(
                name: "CustomerCode",
                table: "FoodOrders");

            migrationBuilder.DropColumn(
                name: "CustomerUserId",
                table: "FoodOrders");

            migrationBuilder.DropColumn(
                name: "CustomerCode",
                table: "Bookings");

            migrationBuilder.DropColumn(
                name: "CustomerCode",
                table: "AspNetUsers");
        }
    }
}
