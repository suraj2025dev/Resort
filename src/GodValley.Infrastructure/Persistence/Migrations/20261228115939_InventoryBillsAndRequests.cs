using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GodValley.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InventoryBillsAndRequests : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "HandoverId",
                table: "StockTransaction",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsVoided",
                table: "StockTransaction",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<Guid>(
                name: "PurchaseBillId",
                table: "StockTransaction",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "CategoryId",
                table: "InventoryItems",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ItemCategories",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ItemCategories", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PurchaseBills",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Code = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    BranchId = table.Column<Guid>(type: "uuid", nullable: true),
                    VendorId = table.Column<Guid>(type: "uuid", nullable: true),
                    SupplierBillNumber = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    BillDate = table.Column<DateOnly>(type: "date", nullable: false),
                    SubTotal = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    Discount = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    Vat = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    GrandTotal = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    Note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    RecordedByUserId = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    RecordedByName = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    VoidReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PurchaseBills", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PurchaseBills_Branches_BranchId",
                        column: x => x.BranchId,
                        principalTable: "Branches",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PurchaseBills_Vendors_VendorId",
                        column: x => x.VendorId,
                        principalTable: "Vendors",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "StockRequests",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Code = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    BranchId = table.Column<Guid>(type: "uuid", nullable: true),
                    DepartmentId = table.Column<Guid>(type: "uuid", nullable: true),
                    DepartmentName = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    RequestedByUserId = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    RequestedByName = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    RequestedByStaffId = table.Column<Guid>(type: "uuid", nullable: true),
                    Note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    ClosedByName = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    ClosedReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StockRequests", x => x.Id);
                    table.ForeignKey(
                        name: "FK_StockRequests_Branches_BranchId",
                        column: x => x.BranchId,
                        principalTable: "Branches",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_StockRequests_Departments_DepartmentId",
                        column: x => x.DepartmentId,
                        principalTable: "Departments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_StockRequests_StaffMembers_RequestedByStaffId",
                        column: x => x.RequestedByStaffId,
                        principalTable: "StaffMembers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "StockHandovers",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Code = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    BranchId = table.Column<Guid>(type: "uuid", nullable: true),
                    StockRequestId = table.Column<Guid>(type: "uuid", nullable: true),
                    DepartmentId = table.Column<Guid>(type: "uuid", nullable: true),
                    DepartmentName = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    ReceivedByStaffId = table.Column<Guid>(type: "uuid", nullable: true),
                    ReceivedByName = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    HandedOverByUserId = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    HandedOverByName = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    HandedOverAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StockHandovers", x => x.Id);
                    table.ForeignKey(
                        name: "FK_StockHandovers_Branches_BranchId",
                        column: x => x.BranchId,
                        principalTable: "Branches",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_StockHandovers_Departments_DepartmentId",
                        column: x => x.DepartmentId,
                        principalTable: "Departments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_StockHandovers_StaffMembers_ReceivedByStaffId",
                        column: x => x.ReceivedByStaffId,
                        principalTable: "StaffMembers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_StockHandovers_StockRequests_StockRequestId",
                        column: x => x.StockRequestId,
                        principalTable: "StockRequests",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "StockRequestLine",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    StockRequestId = table.Column<Guid>(type: "uuid", nullable: false),
                    InventoryItemId = table.Column<Guid>(type: "uuid", nullable: false),
                    Quantity = table.Column<decimal>(type: "numeric(14,3)", precision: 14, scale: 3, nullable: false),
                    QuantityGiven = table.Column<decimal>(type: "numeric(14,3)", precision: 14, scale: 3, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StockRequestLine", x => x.Id);
                    table.ForeignKey(
                        name: "FK_StockRequestLine_InventoryItems_InventoryItemId",
                        column: x => x.InventoryItemId,
                        principalTable: "InventoryItems",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_StockRequestLine_StockRequests_StockRequestId",
                        column: x => x.StockRequestId,
                        principalTable: "StockRequests",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_StockTransaction_HandoverId",
                table: "StockTransaction",
                column: "HandoverId");

            migrationBuilder.CreateIndex(
                name: "IX_StockTransaction_PurchaseBillId",
                table: "StockTransaction",
                column: "PurchaseBillId");

            migrationBuilder.CreateIndex(
                name: "IX_InventoryItems_CategoryId",
                table: "InventoryItems",
                column: "CategoryId");

            migrationBuilder.CreateIndex(
                name: "IX_ItemCategories_Name",
                table: "ItemCategories",
                column: "Name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseBills_BillDate",
                table: "PurchaseBills",
                column: "BillDate");

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseBills_BranchId",
                table: "PurchaseBills",
                column: "BranchId");

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseBills_Code",
                table: "PurchaseBills",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseBills_VendorId",
                table: "PurchaseBills",
                column: "VendorId");

            migrationBuilder.CreateIndex(
                name: "IX_StockHandovers_BranchId",
                table: "StockHandovers",
                column: "BranchId");

            migrationBuilder.CreateIndex(
                name: "IX_StockHandovers_Code",
                table: "StockHandovers",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_StockHandovers_DepartmentId",
                table: "StockHandovers",
                column: "DepartmentId");

            migrationBuilder.CreateIndex(
                name: "IX_StockHandovers_ReceivedByStaffId",
                table: "StockHandovers",
                column: "ReceivedByStaffId");

            migrationBuilder.CreateIndex(
                name: "IX_StockHandovers_StockRequestId",
                table: "StockHandovers",
                column: "StockRequestId");

            migrationBuilder.CreateIndex(
                name: "IX_StockRequestLine_InventoryItemId",
                table: "StockRequestLine",
                column: "InventoryItemId");

            migrationBuilder.CreateIndex(
                name: "IX_StockRequestLine_StockRequestId",
                table: "StockRequestLine",
                column: "StockRequestId");

            migrationBuilder.CreateIndex(
                name: "IX_StockRequests_BranchId",
                table: "StockRequests",
                column: "BranchId");

            migrationBuilder.CreateIndex(
                name: "IX_StockRequests_Code",
                table: "StockRequests",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_StockRequests_DepartmentId",
                table: "StockRequests",
                column: "DepartmentId");

            migrationBuilder.CreateIndex(
                name: "IX_StockRequests_RequestedByStaffId",
                table: "StockRequests",
                column: "RequestedByStaffId");

            migrationBuilder.CreateIndex(
                name: "IX_StockRequests_Status",
                table: "StockRequests",
                column: "Status");

            // Categories were typed on each item. Spellings that differ only in case or spaces become one category.
            migrationBuilder.Sql("""
                INSERT INTO "ItemCategories" ("Id", "Name", "CreatedAtUtc")
                SELECT gen_random_uuid(), min(btrim("Category")), now() FROM "InventoryItems" WHERE btrim("Category") <> '' GROUP BY lower(btrim("Category"));
                UPDATE "InventoryItems" i SET "CategoryId" = c."Id" FROM "ItemCategories" c WHERE lower(btrim(i."Category")) = lower(c."Name");
                """);

            // Purchases were recorded one item at a time. Each becomes a bill with one line, keeping its vendor, lot, price, date and
            // the person who recorded it. Quantities in stock are not touched. Older usage stays as it is, without a handover.
            migrationBuilder.Sql("""
                UPDATE "StockTransaction" SET "PurchaseBillId" = gen_random_uuid() WHERE "Type" = 0;
                INSERT INTO "PurchaseBills" ("Id", "Code", "BranchId", "VendorId", "BillDate", "SubTotal", "Discount", "Vat", "GrandTotal", "Note",
                    "RecordedByUserId", "RecordedByName", "Status", "CreatedAtUtc")
                SELECT t."PurchaseBillId", 'PUR' || lpad((row_number() OVER (ORDER BY t."Date", t."Id"))::text, 6, '0'), i."BranchId",
                    (SELECT v."Id" FROM "Vendors" v WHERE v."Id" = t."VendorId"), t."Date", round(t."Quantity" * t."UnitPrice", 2), 0, 0,
                    round(t."Quantity" * t."UnitPrice", 2), t."Note", l."UserId", l."UserName", 0, COALESCE(l."AtUtc", t."Date"::timestamp AT TIME ZONE 'UTC')
                FROM "StockTransaction" t
                JOIN "InventoryItems" i ON i."Id" = t."InventoryItemId"
                LEFT JOIN LATERAL (SELECT a."UserId", a."UserName", a."AtUtc" FROM "ActivityLog" a WHERE a."SubjectId" = t."Id" AND a."Action" = 0
                    ORDER BY a."AtUtc" LIMIT 1) l ON true
                WHERE t."Type" = 0;
                INSERT INTO code_sequences (prefix, last_value) SELECT 'PUR', count(*) FROM "PurchaseBills" HAVING count(*) > 0;
                """);

            // Asking for items is new: every staff role can do it until the administrator decides otherwise.
            migrationBuilder.Sql("""
                UPDATE "StaffRoles" SET "Permissions" = array_append("Permissions", 'inventory.request') WHERE NOT 'inventory.request' = ANY ("Permissions");
                """);

            migrationBuilder.DropColumn(
                name: "Category",
                table: "InventoryItems");

            migrationBuilder.DropColumn(
                name: "ReorderLevel",
                table: "InventoryItems");

            migrationBuilder.AddForeignKey(
                name: "FK_InventoryItems_ItemCategories_CategoryId",
                table: "InventoryItems",
                column: "CategoryId",
                principalTable: "ItemCategories",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_StockTransaction_PurchaseBills_PurchaseBillId",
                table: "StockTransaction",
                column: "PurchaseBillId",
                principalTable: "PurchaseBills",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_StockTransaction_StockHandovers_HandoverId",
                table: "StockTransaction",
                column: "HandoverId",
                principalTable: "StockHandovers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_InventoryItems_ItemCategories_CategoryId",
                table: "InventoryItems");

            migrationBuilder.DropForeignKey(
                name: "FK_StockTransaction_PurchaseBills_PurchaseBillId",
                table: "StockTransaction");

            migrationBuilder.DropForeignKey(
                name: "FK_StockTransaction_StockHandovers_HandoverId",
                table: "StockTransaction");

            migrationBuilder.AddColumn<string>(
                name: "Category",
                table: "InventoryItems",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.Sql("""
                UPDATE "InventoryItems" i SET "Category" = c."Name" FROM "ItemCategories" c WHERE c."Id" = i."CategoryId";
                DELETE FROM "StockTransaction" WHERE "IsVoided";
                UPDATE "StaffRoles" SET "Permissions" = array_remove("Permissions", 'inventory.request');
                DELETE FROM code_sequences WHERE prefix = 'PUR';
                """);

            migrationBuilder.DropTable(
                name: "ItemCategories");

            migrationBuilder.DropTable(
                name: "PurchaseBills");

            migrationBuilder.DropTable(
                name: "StockHandovers");

            migrationBuilder.DropTable(
                name: "StockRequestLine");

            migrationBuilder.DropTable(
                name: "StockRequests");

            migrationBuilder.DropIndex(
                name: "IX_StockTransaction_HandoverId",
                table: "StockTransaction");

            migrationBuilder.DropIndex(
                name: "IX_StockTransaction_PurchaseBillId",
                table: "StockTransaction");

            migrationBuilder.DropIndex(
                name: "IX_InventoryItems_CategoryId",
                table: "InventoryItems");

            migrationBuilder.DropColumn(
                name: "HandoverId",
                table: "StockTransaction");

            migrationBuilder.DropColumn(
                name: "IsVoided",
                table: "StockTransaction");

            migrationBuilder.DropColumn(
                name: "PurchaseBillId",
                table: "StockTransaction");

            migrationBuilder.DropColumn(
                name: "CategoryId",
                table: "InventoryItems");

            migrationBuilder.AddColumn<decimal>(
                name: "ReorderLevel",
                table: "InventoryItems",
                type: "numeric(14,3)",
                precision: 14,
                scale: 3,
                nullable: false,
                defaultValue: 0m);
        }
    }
}
