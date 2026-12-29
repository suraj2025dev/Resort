using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GodValley.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class BookingHoldsAndVoidedBills : Migration
    {
        /// <summary>
        /// Voiding a stay's final invoice used to leave the stay fully paid and its room service settled, so billing it again asked
        /// for NPR 0. For stays with a voided invoice and no paid one, this takes off what the voided bills added and puts the
        /// room service back on the room. The activity log tells a bill from an advance: a bill changes the amount paid in the
        /// same save as its invoice. The correction is logged too. Running it again changes nothing.
        /// </summary>
        public const string CorrectVoidedStays = """
            CREATE TEMP TABLE voided_stays ON COMMIT DROP AS
            SELECT b."Id" FROM "Bookings" b
            WHERE b."Status" <> 4
              AND EXISTS (SELECT 1 FROM "Invoices" i WHERE i."BookingId" = b."Id" AND i."Status" = 2)
              AND NOT EXISTS (SELECT 1 FROM "Invoices" i WHERE i."BookingId" = b."Id" AND i."Status" = 1);

            CREATE TEMP TABLE voided_stay_amounts ON COMMIT DROP AS
            SELECT b."Id", b."Code", b."BranchId", b."AmountPaid" AS before, b."AmountPaid" - x.billed AS after, x.total
            FROM "Bookings" b
            JOIN (SELECT s."Id", sum(replace(m[2], ',', '')::numeric - replace(m[1], ',', '')::numeric) AS billed,
                         max(replace(m[2], ',', '')::numeric) AS total
                  FROM voided_stays s
                  JOIN "ActivityLog" a ON a."SubjectId" = s."Id" AND a."Subject" = 'Booking' AND a."Action" = 1
                  CROSS JOIN LATERAL regexp_match(a."Details", 'Amount paid: ([0-9,.]+) → ([0-9,.]+)') m
                  WHERE m IS NOT NULL
                    AND EXISTS (SELECT 1 FROM "ActivityLog" l JOIN "Invoices" i ON i."Id" = l."SubjectId"
                                WHERE l."Subject" = 'Invoice' AND l."AtUtc" = a."AtUtc" AND i."BookingId" = s."Id")
                  GROUP BY s."Id") x ON x."Id" = b."Id"
            WHERE x.billed > 0 AND b."AmountPaid" >= x.billed;

            UPDATE "Bookings" b
            SET "AmountPaid" = c.after, "PaymentStatus" = CASE WHEN c.after <= 0 THEN 0 WHEN c.after >= c.total THEN 2 ELSE 1 END
            FROM voided_stay_amounts c WHERE c."Id" = b."Id";

            -- Logged at the time of the last voiding of the stay, so a second run finds the bills already taken off.
            INSERT INTO "ActivityLog" ("Id", "AtUtc", "UserName", "Action", "Subject", "SubjectId", "Reference", "Details", "BranchId")
            SELECT gen_random_uuid(), (SELECT max(l."AtUtc") FROM "ActivityLog" l JOIN "Invoices" i ON i."Id" = l."SubjectId"
                                       WHERE l."Subject" = 'Invoice' AND i."BookingId" = c."Id"),
                   'System', 1, 'Booking', c."Id", c."Code",
                   'Amount paid: ' || trim_scale(c.before) || ' → ' || trim_scale(c.after) || ' (corrected: its invoice was voided)', c."BranchId"
            FROM voided_stay_amounts c;

            UPDATE "FoodOrders" o SET "Status" = 1, "InvoiceId" = NULL
            WHERE o."Status" = 2 AND o."BookingId" IN (SELECT "Id" FROM voided_stays)
              AND o."InvoiceId" IN (SELECT "Id" FROM "Invoices" WHERE "BookingId" IS NOT NULL AND "Status" = 2);
            """;

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Never used: nothing could set it, so it is 0 everywhere.
            migrationBuilder.DropColumn(
                name: "DiscountPercent",
                table: "Bookings");

            migrationBuilder.AddColumn<DateTime>(
                name: "HoldUntilUtc",
                table: "Bookings",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.Sql(CorrectVoidedStays);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "HoldUntilUtc",
                table: "Bookings");

            migrationBuilder.AddColumn<decimal>(
                name: "DiscountPercent",
                table: "Bookings",
                type: "numeric(6,2)",
                precision: 6,
                scale: 2,
                nullable: false,
                defaultValue: 0m);
        }
    }
}
