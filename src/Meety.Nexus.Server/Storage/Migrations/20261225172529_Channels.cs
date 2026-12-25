using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Meety.Nexus.Server.Storage.Migrations
{
    /// <inheritdoc />
    public partial class Channels : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_conversations_direct_pair",
                table: "conversations");

            migrationBuilder.DropCheckConstraint(
                name: "ck_conversations_kind",
                table: "conversations");

            migrationBuilder.AlterColumn<string>(
                name: "name",
                table: "conversations",
                type: "character varying(80)",
                maxLength: 80,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(64)",
                oldMaxLength: 64,
                oldNullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "archived_at",
                table: "conversations",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "joins_new_users",
                table: "conversations",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "name_key",
                table: "conversations",
                type: "character varying(80)",
                maxLength: 80,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "topic",
                table: "conversations",
                type: "character varying(250)",
                maxLength: 250,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "visibility",
                table: "conversations",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "notify",
                table: "conversation_members",
                type: "character varying(16)",
                maxLength: 16,
                nullable: false,
                defaultValue: "all");

            migrationBuilder.CreateIndex(
                name: "IX_conversations_name_key",
                table: "conversations",
                column: "name_key",
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_conversations_channel",
                table: "conversations",
                sql: "(kind = 'channel') = (visibility IS NOT NULL) AND (kind = 'channel') = (name_key IS NOT NULL) AND (kind <> 'channel' OR name IS NOT NULL) AND (kind = 'channel' OR (topic IS NULL AND archived_at IS NULL AND NOT joins_new_users))");

            migrationBuilder.AddCheckConstraint(
                name: "ck_conversations_direct_pair",
                table: "conversations",
                sql: "(kind = 'direct') = (pair_key IS NOT NULL) AND (kind <> 'direct' OR name IS NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_conversations_kind",
                table: "conversations",
                sql: "kind IN ('direct', 'group', 'channel')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_conversations_visibility",
                table: "conversations",
                sql: "visibility IS NULL OR visibility IN ('public', 'private')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_conversation_members_notify",
                table: "conversation_members",
                sql: "notify IN ('all', 'mentions', 'nothing')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_conversations_name_key",
                table: "conversations");

            migrationBuilder.DropCheckConstraint(
                name: "ck_conversations_channel",
                table: "conversations");

            migrationBuilder.DropCheckConstraint(
                name: "ck_conversations_direct_pair",
                table: "conversations");

            migrationBuilder.DropCheckConstraint(
                name: "ck_conversations_kind",
                table: "conversations");

            migrationBuilder.DropCheckConstraint(
                name: "ck_conversations_visibility",
                table: "conversations");

            migrationBuilder.DropCheckConstraint(
                name: "ck_conversation_members_notify",
                table: "conversation_members");

            migrationBuilder.DropColumn(
                name: "archived_at",
                table: "conversations");

            migrationBuilder.DropColumn(
                name: "joins_new_users",
                table: "conversations");

            migrationBuilder.DropColumn(
                name: "name_key",
                table: "conversations");

            migrationBuilder.DropColumn(
                name: "topic",
                table: "conversations");

            migrationBuilder.DropColumn(
                name: "visibility",
                table: "conversations");

            migrationBuilder.DropColumn(
                name: "notify",
                table: "conversation_members");

            migrationBuilder.AlterColumn<string>(
                name: "name",
                table: "conversations",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(80)",
                oldMaxLength: 80,
                oldNullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_conversations_direct_pair",
                table: "conversations",
                sql: "(kind = 'direct') = (pair_key IS NOT NULL) AND (kind = 'group' OR name IS NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_conversations_kind",
                table: "conversations",
                sql: "kind IN ('direct', 'group')");
        }
    }
}
