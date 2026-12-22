using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GodValley.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class WebsiteSections : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "HasOwnItems",
                table: "ContentBlocks",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "IsHidden",
                table: "ContentBlocks",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "LinkText",
                table: "ContentBlocks",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "LinkUrl",
                table: "ContentBlocks",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Section",
                table: "ContentBlocks",
                type: "character varying(80)",
                maxLength: 80,
                nullable: true);

            // The old demo rows gave way to the standard content in SiteCatalog. Lists that were edited in the admin panel are
            // kept and become entries of the matching section; edited sections keep their text. Untouched demo rows are removed.
            migrationBuilder.Sql("""
                UPDATE "ContentBlocks" SET "Section" = 'features'
                WHERE "Page" = 'HOME' AND "Key" LIKE 'feature_'
                  AND EXISTS (SELECT 1 FROM "ContentBlocks" e WHERE e."Page" = 'HOME' AND e."Key" LIKE 'feature_' AND e."UpdatedAtUtc" IS NOT NULL);
                UPDATE "ContentBlocks" SET "Section" = 'features'
                WHERE "Page" = 'ABOUT' AND "Key" IN ('resort-features', 'room-features', 'services')
                  AND EXISTS (SELECT 1 FROM "ContentBlocks" e WHERE e."Page" = 'ABOUT' AND e."Key" IN ('resort-features', 'room-features', 'services') AND e."UpdatedAtUtc" IS NOT NULL);
                UPDATE "ContentBlocks" SET "Page" = 'HOME', "Section" = 'services', "Key" = 'services-' || "Key"
                WHERE "Page" = 'SERVICES'
                  AND EXISTS (SELECT 1 FROM "ContentBlocks" e WHERE e."Page" = 'SERVICES' AND e."UpdatedAtUtc" IS NOT NULL);
                DELETE FROM "ContentBlocks" WHERE "Section" IS NULL AND "UpdatedAtUtc" IS NULL;
                """);
         }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "HasOwnItems",
                table: "ContentBlocks");

            migrationBuilder.DropColumn(
                name: "IsHidden",
                table: "ContentBlocks");

            migrationBuilder.DropColumn(
                name: "LinkText",
                table: "ContentBlocks");

            migrationBuilder.DropColumn(
                name: "LinkUrl",
                table: "ContentBlocks");

            migrationBuilder.DropColumn(
                name: "Section",
                table: "ContentBlocks");
        }
    }
}
