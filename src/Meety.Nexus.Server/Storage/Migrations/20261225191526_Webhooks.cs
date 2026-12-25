using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Meety.Nexus.Server.Storage.Migrations
{
    /// <inheritdoc />
    public partial class Webhooks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "webhook_id",
                table: "messages",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "channel_webhooks",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    conversation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    token_hash = table.Column<byte[]>(type: "bytea", maxLength: 32, nullable: true),
                    token_key = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    last_used_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    removed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_channel_webhooks", x => x.id);
                    table.CheckConstraint("ck_channel_webhooks_secret_until_removed", "(removed_at IS NULL) = (token_hash IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_channel_webhooks_conversations_conversation_id",
                        column: x => x.conversation_id,
                        principalTable: "conversations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_channel_webhooks_users_created_by",
                        column: x => x.created_by,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "IX_messages_webhook_id_request_id",
                table: "messages",
                columns: new[] { "webhook_id", "request_id" },
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_messages_author_or_webhook",
                table: "messages",
                sql: "author_id IS NULL OR webhook_id IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_channel_webhooks_conversation_id",
                table: "channel_webhooks",
                column: "conversation_id");

            migrationBuilder.CreateIndex(
                name: "IX_channel_webhooks_created_by",
                table: "channel_webhooks",
                column: "created_by");

            migrationBuilder.CreateIndex(
                name: "IX_channel_webhooks_token_hash",
                table: "channel_webhooks",
                column: "token_hash",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_messages_channel_webhooks_webhook_id",
                table: "messages",
                column: "webhook_id",
                principalTable: "channel_webhooks",
                principalColumn: "id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_messages_channel_webhooks_webhook_id",
                table: "messages");

            migrationBuilder.DropTable(
                name: "channel_webhooks");

            migrationBuilder.DropIndex(
                name: "IX_messages_webhook_id_request_id",
                table: "messages");

            migrationBuilder.DropCheckConstraint(
                name: "ck_messages_author_or_webhook",
                table: "messages");

            migrationBuilder.DropColumn(
                name: "webhook_id",
                table: "messages");
        }
    }
}
