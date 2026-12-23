using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GodValley.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class StaffBranches : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_InventoryItems_Code",
                table: "InventoryItems");

            migrationBuilder.AddColumn<Guid>(
                name: "BranchId",
                table: "WorkTasks",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "BranchId",
                table: "Invoices",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "BranchName",
                table: "Invoices",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "BranchId",
                table: "InventoryItems",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "BranchId",
                table: "FoodOrders",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "BranchId",
                table: "ActivityLog",
                type: "uuid",
                nullable: true);

            // Staff only see their own branch from now on, so everything gets one. Staff and records without a branch go to the main
            // branch, the active one with most rooms (or else the oldest), where this data has been until now. The administrator can
            // move people afterwards. Without an active branch nobody is limited, and the first one saved picks everything up (BranchService).
            const string main = """
                (SELECT b."Id" FROM "Branches" b WHERE b."IsActive"
                 ORDER BY (SELECT count(*) FROM "RoomUnit" u WHERE u."BranchId" = b."Id") DESC, b."CreatedAtUtc", b."Id" LIMIT 1)
                """;
            migrationBuilder.Sql($"""
                UPDATE "StaffMembers" SET "BranchId" = {main} WHERE "BranchId" IS NULL;
                UPDATE "Bookings" x SET "BranchId" = b."Id", "BranchName" = b."Title" FROM "Branches" b WHERE x."BranchId" IS NULL AND b."Id" = {main};
                UPDATE "TableReservations" x SET "BranchId" = b."Id", "BranchName" = b."Title" FROM "Branches" b WHERE x."BranchId" IS NULL AND b."Id" = {main};

                UPDATE "FoodOrders" x SET "BranchId" = COALESCE(
                    (SELECT k."BranchId" FROM "Bookings" k WHERE k."Id" = x."BookingId"),
                    (SELECT b."Id" FROM "Branches" b WHERE b."Title" = x."BranchName" ORDER BY b."CreatedAtUtc" LIMIT 1),
                    (SELECT t."BranchId" FROM "DiningTables" t WHERE t."Id" = x."TableId"), {main});
                UPDATE "FoodOrders" x SET "BranchName" = b."Title" FROM "Branches" b WHERE b."Id" = x."BranchId" AND x."BranchName" IS NULL;

                UPDATE "Invoices" x SET "BranchId" = COALESCE(
                    (SELECT k."BranchId" FROM "Bookings" k WHERE k."Id" = x."BookingId"),
                    (SELECT o."BranchId" FROM "FoodOrders" o WHERE o."Id" = x."FoodOrderId"), {main});
                UPDATE "Invoices" x SET "BranchName" = b."Title" FROM "Branches" b WHERE b."Id" = x."BranchId";

                UPDATE "WorkTasks" x SET "BranchId" = COALESCE(
                    (SELECT k."BranchId" FROM "Bookings" k WHERE k."Id" = x."BookingId"),
                    (SELECT s."BranchId" FROM "StaffMembers" s WHERE s."Id" = x."AssignedToStaffId"),
                    (SELECT s."BranchId" FROM "StaffMembers" s WHERE s."UserId" = x."AssignedByUserId" LIMIT 1), {main});
                UPDATE "InventoryItems" SET "BranchId" = {main};

                -- History follows the record it is about, or else the person who did it.
                CREATE TEMP TABLE record_branch ON COMMIT DROP AS
                    SELECT "Id", "BranchId" FROM "Bookings" UNION ALL SELECT "Id", "BranchId" FROM "TableReservations"
                    UNION ALL SELECT "Id", "BranchId" FROM "FoodOrders" UNION ALL SELECT "Id", "BranchId" FROM "Invoices"
                    UNION ALL SELECT "Id", "BranchId" FROM "WorkTasks" UNION ALL SELECT "Id", "BranchId" FROM "InventoryItems"
                    UNION ALL SELECT "Id", "BranchId" FROM "RoomUnit" UNION ALL SELECT "Id", "BranchId" FROM "DiningTables"
                    UNION ALL SELECT "Id", "BranchId" FROM "StaffMembers"
                    UNION ALL SELECT r."Id", k."BranchId" FROM "BookingRoom" r JOIN "Bookings" k ON k."Id" = r."BookingId";
                CREATE INDEX ON record_branch ("Id");
                UPDATE "ActivityLog" a SET "BranchId" = r."BranchId" FROM record_branch r WHERE r."Id" = a."SubjectId";
                UPDATE "ActivityLog" a SET "BranchId" = r."BranchId" FROM record_branch r WHERE a."BranchId" IS NULL AND r."Id" = a."ParentId";
                UPDATE "ActivityLog" a SET "BranchId" = s."BranchId" FROM "StaffMembers" s WHERE a."BranchId" IS NULL AND a."UserId" IS NOT NULL AND s."UserId" = a."UserId";
                """);

            migrationBuilder.CreateIndex(
                name: "IX_WorkTasks_BranchId",
                table: "WorkTasks",
                column: "BranchId");

            migrationBuilder.CreateIndex(
                name: "IX_Invoices_BranchId",
                table: "Invoices",
                column: "BranchId");

            migrationBuilder.CreateIndex(
                name: "IX_InventoryItems_BranchId_Code",
                table: "InventoryItems",
                columns: new[] { "BranchId", "Code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_FoodOrders_BranchId",
                table: "FoodOrders",
                column: "BranchId");

            migrationBuilder.CreateIndex(
                name: "IX_ActivityLog_BranchId_AtUtc",
                table: "ActivityLog",
                columns: new[] { "BranchId", "AtUtc" });

            migrationBuilder.AddForeignKey(
                name: "FK_FoodOrders_Branches_BranchId",
                table: "FoodOrders",
                column: "BranchId",
                principalTable: "Branches",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_InventoryItems_Branches_BranchId",
                table: "InventoryItems",
                column: "BranchId",
                principalTable: "Branches",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Invoices_Branches_BranchId",
                table: "Invoices",
                column: "BranchId",
                principalTable: "Branches",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_WorkTasks_Branches_BranchId",
                table: "WorkTasks",
                column: "BranchId",
                principalTable: "Branches",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_FoodOrders_Branches_BranchId",
                table: "FoodOrders");

            migrationBuilder.DropForeignKey(
                name: "FK_InventoryItems_Branches_BranchId",
                table: "InventoryItems");

            migrationBuilder.DropForeignKey(
                name: "FK_Invoices_Branches_BranchId",
                table: "Invoices");

            migrationBuilder.DropForeignKey(
                name: "FK_WorkTasks_Branches_BranchId",
                table: "WorkTasks");

            migrationBuilder.DropIndex(
                name: "IX_WorkTasks_BranchId",
                table: "WorkTasks");

            migrationBuilder.DropIndex(
                name: "IX_Invoices_BranchId",
                table: "Invoices");

            migrationBuilder.DropIndex(
                name: "IX_InventoryItems_BranchId_Code",
                table: "InventoryItems");

            migrationBuilder.DropIndex(
                name: "IX_FoodOrders_BranchId",
                table: "FoodOrders");

            migrationBuilder.DropIndex(
                name: "IX_ActivityLog_BranchId_AtUtc",
                table: "ActivityLog");

            migrationBuilder.DropColumn(
                name: "BranchId",
                table: "WorkTasks");

            migrationBuilder.DropColumn(
                name: "BranchId",
                table: "Invoices");

            migrationBuilder.DropColumn(
                name: "BranchName",
                table: "Invoices");

            migrationBuilder.DropColumn(
                name: "BranchId",
                table: "InventoryItems");

            migrationBuilder.DropColumn(
                name: "BranchId",
                table: "FoodOrders");

            migrationBuilder.DropColumn(
                name: "BranchId",
                table: "ActivityLog");

            migrationBuilder.CreateIndex(
                name: "IX_InventoryItems_Code",
                table: "InventoryItems",
                column: "Code",
                unique: true);
        }
    }
}
