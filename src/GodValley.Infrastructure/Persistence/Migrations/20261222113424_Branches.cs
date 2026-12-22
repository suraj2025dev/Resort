using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GodValley.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Branches : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_RoomUnit_RoomNumber",
                table: "RoomUnit");

            migrationBuilder.DropIndex(
                name: "IX_DiningTables_ShortCode",
                table: "DiningTables");

            migrationBuilder.AddColumn<Guid>(
                name: "BranchId",
                table: "TableReservations",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "BranchName",
                table: "TableReservations",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "BranchId",
                table: "RoomUnit",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "BranchName",
                table: "FoodOrders",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "BranchId",
                table: "DiningTables",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "DisplayOrder",
                table: "Branches",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "InfoEmail",
                table: "Branches",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "MapEmbedUrl",
                table: "Branches",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Phones",
                table: "Branches",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ReservationEmail",
                table: "Branches",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "ShowOnWebsite",
                table: "Branches",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<Guid>(
                name: "BranchId",
                table: "Bookings",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "BranchName",
                table: "Bookings",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            // Rooms, tables and bookings made before branches had any belong to the resort's main branch: the active one named in
            // the resort's address, or else the oldest. It takes over the resort's contact details, which used to be the only ones.
            // Without an active branch nothing changes, and the first one created later picks them up (BranchService).
            const string main = """
                (SELECT b."Id" FROM "Branches" b WHERE b."IsActive"
                 ORDER BY EXISTS (SELECT 1 FROM "ResortProfiles" p WHERE position(lower(b."Title") in lower(p."Address")) > 0) DESC,
                          b."CreatedAtUtc", b."Id" LIMIT 1)
                """;
            migrationBuilder.Sql($"""
                UPDATE "RoomUnit" SET "BranchId" = {main};
                UPDATE "DiningTables" SET "BranchId" = {main};
                UPDATE "Bookings" x SET "BranchId" = b."Id", "BranchName" = b."Title" FROM "Branches" b WHERE b."Id" = {main};
                UPDATE "TableReservations" x SET "BranchId" = b."Id", "BranchName" = b."Title" FROM "Branches" b WHERE b."Id" = {main};
                UPDATE "FoodOrders" x SET "BranchName" = b."Title" FROM "Branches" b WHERE b."Id" = {main};
                UPDATE "Branches" t SET "Address" = COALESCE(t."Address", p."Address"), "Phones" = p."Phones", "InfoEmail" = p."InfoEmail",
                       "ReservationEmail" = p."ReservationEmail", "MapEmbedUrl" = CASE WHEN p."MapEmbedUrl" LIKE 'https://%' THEN p."MapEmbedUrl" END
                  FROM (SELECT * FROM "ResortProfiles" LIMIT 1) p WHERE t."Id" = {main};
                """);

            migrationBuilder.CreateIndex(
                name: "IX_TableReservations_BranchId",
                table: "TableReservations",
                column: "BranchId");

            migrationBuilder.CreateIndex(
                name: "IX_RoomUnit_BranchId_RoomNumber",
                table: "RoomUnit",
                columns: new[] { "BranchId", "RoomNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DiningTables_BranchId_ShortCode",
                table: "DiningTables",
                columns: new[] { "BranchId", "ShortCode" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Bookings_BranchId",
                table: "Bookings",
                column: "BranchId");

            migrationBuilder.AddForeignKey(
                name: "FK_Bookings_Branches_BranchId",
                table: "Bookings",
                column: "BranchId",
                principalTable: "Branches",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_DiningTables_Branches_BranchId",
                table: "DiningTables",
                column: "BranchId",
                principalTable: "Branches",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_RoomUnit_Branches_BranchId",
                table: "RoomUnit",
                column: "BranchId",
                principalTable: "Branches",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_TableReservations_Branches_BranchId",
                table: "TableReservations",
                column: "BranchId",
                principalTable: "Branches",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Bookings_Branches_BranchId",
                table: "Bookings");

            migrationBuilder.DropForeignKey(
                name: "FK_DiningTables_Branches_BranchId",
                table: "DiningTables");

            migrationBuilder.DropForeignKey(
                name: "FK_RoomUnit_Branches_BranchId",
                table: "RoomUnit");

            migrationBuilder.DropForeignKey(
                name: "FK_TableReservations_Branches_BranchId",
                table: "TableReservations");

            migrationBuilder.DropIndex(
                name: "IX_TableReservations_BranchId",
                table: "TableReservations");

            migrationBuilder.DropIndex(
                name: "IX_RoomUnit_BranchId_RoomNumber",
                table: "RoomUnit");

            migrationBuilder.DropIndex(
                name: "IX_DiningTables_BranchId_ShortCode",
                table: "DiningTables");

            migrationBuilder.DropIndex(
                name: "IX_Bookings_BranchId",
                table: "Bookings");

            migrationBuilder.DropColumn(
                name: "BranchId",
                table: "TableReservations");

            migrationBuilder.DropColumn(
                name: "BranchName",
                table: "TableReservations");

            migrationBuilder.DropColumn(
                name: "BranchId",
                table: "RoomUnit");

            migrationBuilder.DropColumn(
                name: "BranchName",
                table: "FoodOrders");

            migrationBuilder.DropColumn(
                name: "BranchId",
                table: "DiningTables");

            migrationBuilder.DropColumn(
                name: "DisplayOrder",
                table: "Branches");

            migrationBuilder.DropColumn(
                name: "InfoEmail",
                table: "Branches");

            migrationBuilder.DropColumn(
                name: "MapEmbedUrl",
                table: "Branches");

            migrationBuilder.DropColumn(
                name: "Phones",
                table: "Branches");

            migrationBuilder.DropColumn(
                name: "ReservationEmail",
                table: "Branches");

            migrationBuilder.DropColumn(
                name: "ShowOnWebsite",
                table: "Branches");

            migrationBuilder.DropColumn(
                name: "BranchId",
                table: "Bookings");

            migrationBuilder.DropColumn(
                name: "BranchName",
                table: "Bookings");

            migrationBuilder.CreateIndex(
                name: "IX_RoomUnit_RoomNumber",
                table: "RoomUnit",
                column: "RoomNumber",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DiningTables_ShortCode",
                table: "DiningTables",
                column: "ShortCode",
                unique: true);
        }
    }
}
