using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GodValley.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ReviewRound2 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Category",
                table: "Packages");

            migrationBuilder.DropColumn(
                name: "Category",
                table: "AdditionalServices");

            migrationBuilder.AddColumn<string>(
                name: "AssignedByUserId",
                table: "WorkTasks",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<List<string>>(
                name: "Amenities",
                table: "RoomUnit",
                type: "text[]",
                nullable: false,
                defaultValueSql: "'{}'");

            migrationBuilder.AddColumn<string>(
                name: "BedInfo",
                table: "RoomUnit",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Description",
                table: "RoomUnit",
                type: "character varying(4000)",
                maxLength: 4000,
                nullable: true);

            migrationBuilder.AddColumn<List<string>>(
                name: "Images",
                table: "RoomUnit",
                type: "text[]",
                nullable: false,
                defaultValueSql: "'{}'");

            migrationBuilder.AddColumn<bool>(
                name: "IsActive",
                table: "RoomUnit",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "IsFeatured",
                table: "RoomUnit",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "MaxAdults",
                table: "RoomUnit",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "MaxChildren",
                table: "RoomUnit",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<decimal>(
                name: "RatePerNight",
                table: "RoomUnit",
                type: "numeric(14,2)",
                precision: 14,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "Size",
                table: "RoomUnit",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Tagline",
                table: "RoomUnit",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PlacedByName",
                table: "FoodOrders",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PlacedByUserId",
                table: "FoodOrders",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AddedByName",
                table: "FoodOrderItem",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ServedAtUtc",
                table: "FoodOrderItem",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ServedByName",
                table: "FoodOrderItem",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ServedByUserId",
                table: "FoodOrderItem",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "StaffNotifications",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    Kind = table.Column<int>(type: "integer", nullable: false),
                    Title = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    Message = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    Link = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ReadAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StaffNotifications", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "StaffRoles",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    Description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    Permissions = table.Column<List<string>>(type: "text[]", nullable: false),
                    IsBuiltIn = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StaffRoles", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_StaffNotifications_UserId_CreatedAtUtc",
                table: "StaffNotifications",
                columns: new[] { "UserId", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_StaffRoles_Name",
                table: "StaffRoles",
                column: "Name",
                unique: true);

            // The details move from the room type to its rooms, so every existing room keeps its price, occupancy, text and photos.
            migrationBuilder.Sql("""
                UPDATE "RoomUnit" u SET
                    "Amenities" = r."Amenities",
                    "BedInfo" = r."BedInfo",
                    "Description" = r."Description",
                    "Images" = r."Images",
                    "IsActive" = r."IsActive",
                    "IsFeatured" = r."IsFeatured",
                    "MaxAdults" = r."MaxAdults",
                    "MaxChildren" = r."MaxChildren",
                    "RatePerNight" = r."RatePerNight",
                    "Size" = r."Size",
                    "Tagline" = r."Tagline"
                FROM "Rooms" r WHERE r."Id" = u."RoomId";
                """);
            migrationBuilder.Sql("""ALTER TABLE "RoomUnit" ALTER COLUMN "Amenities" DROP DEFAULT;""");
            migrationBuilder.Sql("""ALTER TABLE "RoomUnit" ALTER COLUMN "Images" DROP DEFAULT;""");

            migrationBuilder.DropColumn(
                name: "Amenities",
                table: "Rooms");

            migrationBuilder.DropColumn(
                name: "BedInfo",
                table: "Rooms");

            migrationBuilder.DropColumn(
                name: "Description",
                table: "Rooms");

            migrationBuilder.DropColumn(
                name: "Images",
                table: "Rooms");

            migrationBuilder.DropColumn(
                name: "IsActive",
                table: "Rooms");

            migrationBuilder.DropColumn(
                name: "IsFeatured",
                table: "Rooms");

            migrationBuilder.DropColumn(
                name: "MaxAdults",
                table: "Rooms");

            migrationBuilder.DropColumn(
                name: "MaxChildren",
                table: "Rooms");

            migrationBuilder.DropColumn(
                name: "RatePerNight",
                table: "Rooms");

            migrationBuilder.DropColumn(
                name: "Size",
                table: "Rooms");

            migrationBuilder.DropColumn(
                name: "Tagline",
                table: "Rooms");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "StaffNotifications");

            migrationBuilder.DropTable(
                name: "StaffRoles");

            migrationBuilder.DropColumn(
                name: "AssignedByUserId",
                table: "WorkTasks");

            migrationBuilder.DropColumn(
                name: "PlacedByName",
                table: "FoodOrders");

            migrationBuilder.DropColumn(
                name: "PlacedByUserId",
                table: "FoodOrders");

            migrationBuilder.DropColumn(
                name: "AddedByName",
                table: "FoodOrderItem");

            migrationBuilder.DropColumn(
                name: "ServedAtUtc",
                table: "FoodOrderItem");

            migrationBuilder.DropColumn(
                name: "ServedByName",
                table: "FoodOrderItem");

            migrationBuilder.DropColumn(
                name: "ServedByUserId",
                table: "FoodOrderItem");

            migrationBuilder.AddColumn<List<string>>(
                name: "Amenities",
                table: "Rooms",
                type: "text[]",
                nullable: false,
                defaultValueSql: "'{}'");

            migrationBuilder.AddColumn<string>(
                name: "BedInfo",
                table: "Rooms",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Description",
                table: "Rooms",
                type: "character varying(4000)",
                maxLength: 4000,
                nullable: true);

            migrationBuilder.AddColumn<List<string>>(
                name: "Images",
                table: "Rooms",
                type: "text[]",
                nullable: false,
                defaultValueSql: "'{}'");

            migrationBuilder.AddColumn<bool>(
                name: "IsActive",
                table: "Rooms",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "IsFeatured",
                table: "Rooms",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "MaxAdults",
                table: "Rooms",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "MaxChildren",
                table: "Rooms",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<decimal>(
                name: "RatePerNight",
                table: "Rooms",
                type: "numeric(14,2)",
                precision: 14,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "Size",
                table: "Rooms",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Tagline",
                table: "Rooms",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Category",
                table: "Packages",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Category",
                table: "AdditionalServices",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            // Back to one set of details per type, taken from its first room.
            migrationBuilder.Sql("""
                UPDATE "Rooms" r SET
                    "Amenities" = u."Amenities",
                    "BedInfo" = u."BedInfo",
                    "Description" = u."Description",
                    "Images" = u."Images",
                    "IsActive" = u."IsActive",
                    "IsFeatured" = u."IsFeatured",
                    "MaxAdults" = u."MaxAdults",
                    "MaxChildren" = u."MaxChildren",
                    "RatePerNight" = u."RatePerNight",
                    "Size" = u."Size",
                    "Tagline" = u."Tagline"
                FROM (SELECT DISTINCT ON ("RoomId") * FROM "RoomUnit" ORDER BY "RoomId", "RoomNumber") u WHERE r."Id" = u."RoomId";
                """);
            migrationBuilder.Sql("""ALTER TABLE "Rooms" ALTER COLUMN "Amenities" DROP DEFAULT;""");
            migrationBuilder.Sql("""ALTER TABLE "Rooms" ALTER COLUMN "Images" DROP DEFAULT;""");

            migrationBuilder.DropColumn(
                name: "Amenities",
                table: "RoomUnit");

            migrationBuilder.DropColumn(
                name: "BedInfo",
                table: "RoomUnit");

            migrationBuilder.DropColumn(
                name: "Description",
                table: "RoomUnit");

            migrationBuilder.DropColumn(
                name: "Images",
                table: "RoomUnit");

            migrationBuilder.DropColumn(
                name: "IsActive",
                table: "RoomUnit");

            migrationBuilder.DropColumn(
                name: "IsFeatured",
                table: "RoomUnit");

            migrationBuilder.DropColumn(
                name: "MaxAdults",
                table: "RoomUnit");

            migrationBuilder.DropColumn(
                name: "MaxChildren",
                table: "RoomUnit");

            migrationBuilder.DropColumn(
                name: "RatePerNight",
                table: "RoomUnit");

            migrationBuilder.DropColumn(
                name: "Size",
                table: "RoomUnit");

            migrationBuilder.DropColumn(
                name: "Tagline",
                table: "RoomUnit");
        }
    }
}
