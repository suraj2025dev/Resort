using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GodValley.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class CustomerChatAndInquiryRemarks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "AnsweredBy",
                table: "Inquiries",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CustomerUserId",
                table: "Inquiries",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ResolvedAtUtc",
                table: "Inquiries",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ResolvedByName",
                table: "Inquiries",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "Conversations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CustomerUserId = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    CustomerName = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    CustomerCode = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    LastMessageAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    LastMessagePreview = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    LastFromCustomer = table.Column<bool>(type: "boolean", nullable: false),
                    CustomerReadAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    StaffReadAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Conversations", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ChatMessages",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ConversationId = table.Column<Guid>(type: "uuid", nullable: false),
                    FromCustomer = table.Column<bool>(type: "boolean", nullable: false),
                    SenderUserId = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    SenderName = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    Text = table.Column<string>(type: "character varying(4300)", maxLength: 4300, nullable: true),
                    SentAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    InquiryId = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChatMessages", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ChatMessages_Conversations_ConversationId",
                        column: x => x.ConversationId,
                        principalTable: "Conversations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ChatMessages_Inquiries_InquiryId",
                        column: x => x.InquiryId,
                        principalTable: "Inquiries",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ChatAttachment",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    MessageId = table.Column<Guid>(type: "uuid", nullable: false),
                    Key = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    Name = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    Kind = table.Column<int>(type: "integer", nullable: false),
                    ContentType = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    Size = table.Column<long>(type: "bigint", nullable: false),
                    DisplayOrder = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChatAttachment", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ChatAttachment_ChatMessages_MessageId",
                        column: x => x.MessageId,
                        principalTable: "ChatMessages",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Inquiries_IsResolved",
                table: "Inquiries",
                column: "IsResolved");

            migrationBuilder.CreateIndex(
                name: "IX_ChatAttachment_MessageId",
                table: "ChatAttachment",
                column: "MessageId");

            migrationBuilder.CreateIndex(
                name: "IX_ChatMessages_ConversationId_SentAtUtc",
                table: "ChatMessages",
                columns: new[] { "ConversationId", "SentAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_ChatMessages_InquiryId",
                table: "ChatMessages",
                column: "InquiryId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Conversations_CustomerUserId",
                table: "Conversations",
                column: "CustomerUserId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Conversations_LastMessageAtUtc",
                table: "Conversations",
                column: "LastMessageAtUtc");

            // Whoever could see inquiries so far, as part of the website content, keeps them and can answer customers. The same
            // for access given to or revoked from single people.
            migrationBuilder.Sql("""
                UPDATE "StaffRoles" SET "Permissions" = array_append("Permissions", 'messages.reply') WHERE 'cms.manage' = ANY ("Permissions") AND NOT 'messages.reply' = ANY ("Permissions");
                UPDATE "StaffMembers" SET "ExtraPermissions" = array_append("ExtraPermissions", 'messages.reply') WHERE 'cms.manage' = ANY ("ExtraPermissions") AND NOT 'messages.reply' = ANY ("ExtraPermissions");
                UPDATE "StaffMembers" SET "RevokedPermissions" = array_append("RevokedPermissions", 'messages.reply') WHERE 'cms.manage' = ANY ("RevokedPermissions") AND NOT 'messages.reply' = ANY ("RevokedPermissions");
                """);

            // Messages from the customer dashboard were stored as inquiries with the account's own email address. Linked to the
            // account, they can be answered in the chat.
            migrationBuilder.Sql("""
                UPDATE "Inquiries" i SET "CustomerUserId" = u."Id" FROM "AspNetUsers" u
                WHERE i."Subject" = 'Message from a customer account' AND u."CustomerCode" IS NOT NULL AND lower(u."Email") = lower(i."Email");
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                UPDATE "StaffRoles" SET "Permissions" = array_remove("Permissions", 'messages.reply');
                UPDATE "StaffMembers" SET "ExtraPermissions" = array_remove("ExtraPermissions", 'messages.reply'), "RevokedPermissions" = array_remove("RevokedPermissions", 'messages.reply');
                """);

            migrationBuilder.DropTable(
                name: "ChatAttachment");

            migrationBuilder.DropTable(
                name: "ChatMessages");

            migrationBuilder.DropTable(
                name: "Conversations");

            migrationBuilder.DropIndex(
                name: "IX_Inquiries_IsResolved",
                table: "Inquiries");

            migrationBuilder.DropColumn(
                name: "AnsweredBy",
                table: "Inquiries");

            migrationBuilder.DropColumn(
                name: "CustomerUserId",
                table: "Inquiries");

            migrationBuilder.DropColumn(
                name: "ResolvedAtUtc",
                table: "Inquiries");

            migrationBuilder.DropColumn(
                name: "ResolvedByName",
                table: "Inquiries");
        }
    }
}
