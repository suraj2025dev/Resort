using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GodValley.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class CustomerReviews : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CustomerUserId",
                table: "Testimonials",
                type: "character varying(450)",
                maxLength: 450,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "DecidedAtUtc",
                table: "Testimonials",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Testimonials_CustomerUserId",
                table: "Testimonials",
                column: "CustomerUserId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Testimonials_CustomerUserId",
                table: "Testimonials");

            migrationBuilder.DropColumn(
                name: "CustomerUserId",
                table: "Testimonials");

            migrationBuilder.DropColumn(
                name: "DecidedAtUtc",
                table: "Testimonials");
        }
    }
}
