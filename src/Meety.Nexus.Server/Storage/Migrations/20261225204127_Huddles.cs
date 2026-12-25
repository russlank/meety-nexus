using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Meety.Nexus.Server.Storage.Migrations
{
    /// <inheritdoc />
    public partial class Huddles : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_messages_kind",
                table: "messages");

            migrationBuilder.DropCheckConstraint(
                name: "ck_messages_text_until_deleted",
                table: "messages");

            migrationBuilder.AddColumn<Guid>(
                name: "huddle_id",
                table: "messages",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "huddles",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    conversation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    started_by = table.Column<Guid>(type: "uuid", nullable: true),
                    state = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ready_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ended_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    end_reason = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    failure = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    deadline = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    meeting_occurrence = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    people = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_huddles", x => x.id);
                    table.CheckConstraint("ck_huddles_deadline", "deadline IS NOT NULL OR state <> 'starting'");
                    table.CheckConstraint("ck_huddles_end_reason", "(end_reason IS NOT NULL) = (state = 'ended') AND (end_reason IS NULL OR end_reason IN ('empty', 'ended', 'timelimit', 'closed', 'other'))");
                    table.CheckConstraint("ck_huddles_failure", "(failure IS NOT NULL) = (state = 'failed') AND (failure IS NULL OR failure IN ('nofreemeeting', 'unavailable'))");
                    table.CheckConstraint("ck_huddles_occurrence_only_while_running", "meeting_occurrence IS NULL OR state = 'running'");
                    table.CheckConstraint("ck_huddles_open_until_ended", "(state IN ('starting', 'running')) = (ended_at IS NULL)");
                    table.CheckConstraint("ck_huddles_people", "people >= 0");
                    table.CheckConstraint("ck_huddles_ready", "ready_at IS NOT NULL OR state IN ('starting', 'failed')");
                    table.CheckConstraint("ck_huddles_state", "state IN ('starting', 'running') OR state IN ('ended', 'failed')");
                    table.ForeignKey(
                        name: "FK_huddles_conversations_conversation_id",
                        column: x => x.conversation_id,
                        principalTable: "conversations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_huddles_users_started_by",
                        column: x => x.started_by,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "huddle_people",
                columns: table => new
                {
                    huddle_id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    participant = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    first_seen_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    present = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_huddle_people", x => new { x.huddle_id, x.user_id });
                    table.ForeignKey(
                        name: "FK_huddle_people_huddles_huddle_id",
                        column: x => x.huddle_id,
                        principalTable: "huddles",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_huddle_people_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_messages_huddle_id",
                table: "messages",
                column: "huddle_id",
                unique: true,
                filter: "huddle_id IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "ck_messages_huddle",
                table: "messages",
                sql: "(kind = 'huddle') = (huddle_id IS NOT NULL) AND (kind <> 'huddle' OR (text IS NULL AND author_id IS NULL AND webhook_id IS NULL AND thread_id IS NULL))");

            migrationBuilder.AddCheckConstraint(
                name: "ck_messages_kind",
                table: "messages",
                sql: "kind IN ('text', 'huddle')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_messages_text_until_deleted",
                table: "messages",
                sql: "kind <> 'text' OR (deleted_at IS NULL) = (text IS NOT NULL)");

            migrationBuilder.CreateIndex(
                name: "IX_huddle_people_user_id",
                table: "huddle_people",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "IX_huddles_started_by",
                table: "huddles",
                column: "started_by");

            migrationBuilder.CreateIndex(
                name: "IX_huddles_state",
                table: "huddles",
                column: "state",
                filter: "state IN ('starting', 'running')");

            migrationBuilder.CreateIndex(
                name: "ix_huddles_one_open",
                table: "huddles",
                column: "conversation_id",
                unique: true,
                filter: "state IN ('starting', 'running')");

            migrationBuilder.AddForeignKey(
                name: "FK_messages_huddles_huddle_id",
                table: "messages",
                column: "huddle_id",
                principalTable: "huddles",
                principalColumn: "id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_messages_huddles_huddle_id",
                table: "messages");

            migrationBuilder.DropTable(
                name: "huddle_people");

            migrationBuilder.DropTable(
                name: "huddles");

            migrationBuilder.DropIndex(
                name: "IX_messages_huddle_id",
                table: "messages");

            migrationBuilder.DropCheckConstraint(
                name: "ck_messages_huddle",
                table: "messages");

            migrationBuilder.DropCheckConstraint(
                name: "ck_messages_kind",
                table: "messages");

            migrationBuilder.DropCheckConstraint(
                name: "ck_messages_text_until_deleted",
                table: "messages");

            migrationBuilder.DropColumn(
                name: "huddle_id",
                table: "messages");

            migrationBuilder.AddCheckConstraint(
                name: "ck_messages_kind",
                table: "messages",
                sql: "kind IN ('text')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_messages_text_until_deleted",
                table: "messages",
                sql: "(deleted_at IS NULL) = (text IS NOT NULL)");
        }
    }
}
