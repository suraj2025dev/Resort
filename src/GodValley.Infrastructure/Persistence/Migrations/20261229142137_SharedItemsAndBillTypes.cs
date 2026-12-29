using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GodValley.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class SharedItemsAndBillTypes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_InventoryItems_Branches_BranchId",
                table: "InventoryItems");

            migrationBuilder.DropForeignKey(
                name: "FK_StockTransaction_InventoryItems_InventoryItemId",
                table: "StockTransaction");

            migrationBuilder.DropIndex(
                name: "IX_InventoryItems_BranchId_Code",
                table: "InventoryItems");

            migrationBuilder.RenameColumn(
                name: "InventoryItemId",
                table: "StockTransaction",
                newName: "ItemStockId");

            migrationBuilder.RenameIndex(
                name: "IX_StockTransaction_InventoryItemId",
                table: "StockTransaction",
                newName: "IX_StockTransaction_ItemStockId");

            migrationBuilder.AddColumn<Guid>(
                name: "BranchId",
                table: "Vendors",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Registration",
                table: "Vendors",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<bool>(
                name: "HasVat",
                table: "StockTransaction",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<decimal>(
                name: "DiscountPercent",
                table: "PurchaseBills",
                type: "numeric(6,3)",
                precision: 6,
                scale: 3,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "TaxableAmount",
                table: "PurchaseBills",
                type: "numeric(14,2)",
                precision: 14,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<int>(
                name: "Type",
                table: "PurchaseBills",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<decimal>(
                name: "VatRate",
                table: "PurchaseBills",
                type: "numeric(6,4)",
                precision: 6,
                scale: 4,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ItemStocks",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ItemId = table.Column<Guid>(type: "uuid", nullable: false),
                    BranchId = table.Column<Guid>(type: "uuid", nullable: true),
                    QuantityOnHand = table.Column<decimal>(type: "numeric(14,3)", precision: 14, scale: 3, nullable: false),
                    LastUnitPrice = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ItemStocks", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ItemStocks_Branches_BranchId",
                        column: x => x.BranchId,
                        principalTable: "Branches",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ItemStocks_InventoryItems_ItemId",
                        column: x => x.ItemId,
                        principalTable: "InventoryItems",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            // Every branch had its own items. What a branch had of an item becomes its stock record, under the same id, so all
            // purchases and usage stay connected. The same item at several branches (same code, name and unit) becomes one heading.
            migrationBuilder.Sql("""
                CREATE TEMP TABLE item_map ON COMMIT DROP AS
                SELECT "Id" AS old_id, first_value("Id") OVER (PARTITION BY "Code", lower(btrim("Name")), "UnitId" ORDER BY "CreatedAtUtc", "Id") AS new_id
                FROM "InventoryItems";

                INSERT INTO "ItemStocks" ("Id", "ItemId", "BranchId", "QuantityOnHand", "LastUnitPrice", "CreatedAtUtc", "UpdatedAtUtc")
                SELECT i."Id", m.new_id, i."BranchId", i."QuantityOnHand", i."LastUnitPrice", i."CreatedAtUtc", i."UpdatedAtUtc"
                FROM "InventoryItems" i JOIN item_map m ON m.old_id = i."Id"
                WHERE i."QuantityOnHand" <> 0 OR EXISTS (SELECT 1 FROM "StockTransaction" t WHERE t."ItemStockId" = i."Id");

                UPDATE "StockRequestLine" l SET "InventoryItemId" = m.new_id FROM item_map m WHERE m.old_id = l."InventoryItemId" AND m.new_id <> m.old_id;
                UPDATE "InventoryItems" i SET "CategoryId" = (SELECT o."CategoryId" FROM item_map m JOIN "InventoryItems" o ON o."Id" = m.old_id
                        WHERE m.new_id = i."Id" AND o."CategoryId" IS NOT NULL ORDER BY o."CreatedAtUtc", o."Id" LIMIT 1)
                    WHERE i."CategoryId" IS NULL;
                DELETE FROM "InventoryItems" i USING item_map m WHERE m.old_id = i."Id" AND m.new_id <> m.old_id;
                """);

            // Different items that used one code at different branches: the later ones get the next free code, such as POT-2.
            migrationBuilder.Sql("""
                DO $$
                DECLARE r record; n int;
                BEGIN
                    FOR r IN SELECT "Id", "Code" FROM (SELECT "Id", "Code", row_number() OVER (PARTITION BY "Code" ORDER BY "CreatedAtUtc", "Id") AS rn
                        FROM "InventoryItems") x WHERE rn > 1 ORDER BY "Code", rn
                    LOOP
                        n := 2;
                        WHILE EXISTS (SELECT 1 FROM "InventoryItems" WHERE "Code" = left(r."Code", 16) || '-' || n) LOOP n := n + 1; END LOOP;
                        UPDATE "InventoryItems" SET "Code" = left(r."Code", 16) || '-' || n WHERE "Id" = r."Id";
                    END LOOP;
                END $$;
                """);

            // Bills with VAT were VAT bills. For the others nobody recorded what they were. The VAT was typed in, so there is no rate.
            migrationBuilder.Sql("""
                UPDATE "PurchaseBills" SET "Type" = 1, "TaxableAmount" = "SubTotal" - "Discount" WHERE "Vat" > 0;
                UPDATE "StockTransaction" t SET "HasVat" = true FROM "PurchaseBills" b WHERE b."Id" = t."PurchaseBillId" AND b."Vat" > 0;
                """);

            migrationBuilder.DropColumn(
                name: "BranchId",
                table: "InventoryItems");

            migrationBuilder.DropColumn(
                name: "LastUnitPrice",
                table: "InventoryItems");

            migrationBuilder.DropColumn(
                name: "QuantityOnHand",
                table: "InventoryItems");

            migrationBuilder.CreateIndex(
                name: "IX_Vendors_BranchId",
                table: "Vendors",
                column: "BranchId");

            migrationBuilder.CreateIndex(
                name: "IX_InventoryItems_Code",
                table: "InventoryItems",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ItemStocks_BranchId_ItemId",
                table: "ItemStocks",
                columns: new[] { "BranchId", "ItemId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ItemStocks_ItemId",
                table: "ItemStocks",
                column: "ItemId");

            migrationBuilder.AddForeignKey(
                name: "FK_StockTransaction_ItemStocks_ItemStockId",
                table: "StockTransaction",
                column: "ItemStockId",
                principalTable: "ItemStocks",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_Vendors_Branches_BranchId",
                table: "Vendors",
                column: "BranchId",
                principalTable: "Branches",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_StockTransaction_ItemStocks_ItemStockId",
                table: "StockTransaction");

            migrationBuilder.DropForeignKey(
                name: "FK_Vendors_Branches_BranchId",
                table: "Vendors");

            migrationBuilder.DropIndex(
                name: "IX_Vendors_BranchId",
                table: "Vendors");

            migrationBuilder.DropIndex(
                name: "IX_InventoryItems_Code",
                table: "InventoryItems");

            migrationBuilder.DropColumn(
                name: "BranchId",
                table: "Vendors");

            migrationBuilder.DropColumn(
                name: "Registration",
                table: "Vendors");

            migrationBuilder.DropColumn(
                name: "HasVat",
                table: "StockTransaction");

            migrationBuilder.DropColumn(
                name: "DiscountPercent",
                table: "PurchaseBills");

            migrationBuilder.DropColumn(
                name: "TaxableAmount",
                table: "PurchaseBills");

            migrationBuilder.DropColumn(
                name: "Type",
                table: "PurchaseBills");

            migrationBuilder.DropColumn(
                name: "VatRate",
                table: "PurchaseBills");

            migrationBuilder.RenameColumn(
                name: "ItemStockId",
                table: "StockTransaction",
                newName: "InventoryItemId");

            migrationBuilder.RenameIndex(
                name: "IX_StockTransaction_ItemStockId",
                table: "StockTransaction",
                newName: "IX_StockTransaction_InventoryItemId");

            migrationBuilder.AddColumn<Guid>(
                name: "BranchId",
                table: "InventoryItems",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "LastUnitPrice",
                table: "InventoryItems",
                type: "numeric(14,2)",
                precision: 14,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "QuantityOnHand",
                table: "InventoryItems",
                type: "numeric(14,3)",
                precision: 14,
                scale: 3,
                nullable: false,
                defaultValue: 0m);

            // Back to one item per branch, under the id of its stock record.
            migrationBuilder.Sql("""
                UPDATE "InventoryItems" i SET "BranchId" = s."BranchId", "QuantityOnHand" = s."QuantityOnHand", "LastUnitPrice" = s."LastUnitPrice"
                FROM "ItemStocks" s WHERE s."Id" = i."Id";
                INSERT INTO "InventoryItems" ("Id", "Code", "Name", "CategoryId", "UnitId", "BranchId", "QuantityOnHand", "LastUnitPrice", "CreatedAtUtc", "UpdatedAtUtc")
                SELECT s."Id", i."Code", i."Name", i."CategoryId", i."UnitId", s."BranchId", s."QuantityOnHand", s."LastUnitPrice", s."CreatedAtUtc", s."UpdatedAtUtc"
                FROM "ItemStocks" s JOIN "InventoryItems" i ON i."Id" = s."ItemId" WHERE s."Id" <> s."ItemId";
                UPDATE "StockRequestLine" l SET "InventoryItemId" = s."Id" FROM "StockRequests" r, "ItemStocks" s
                WHERE r."Id" = l."StockRequestId" AND s."ItemId" = l."InventoryItemId" AND s."BranchId" IS NOT DISTINCT FROM r."BranchId";
                """);

            migrationBuilder.DropTable(
                name: "ItemStocks");

            migrationBuilder.CreateIndex(
                name: "IX_InventoryItems_BranchId_Code",
                table: "InventoryItems",
                columns: new[] { "BranchId", "Code" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_InventoryItems_Branches_BranchId",
                table: "InventoryItems",
                column: "BranchId",
                principalTable: "Branches",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_StockTransaction_InventoryItems_InventoryItemId",
                table: "StockTransaction",
                column: "InventoryItemId",
                principalTable: "InventoryItems",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }
    }
}
