using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Meety.Nexus.Server.Storage.Migrations
{
    /// <inheritdoc />
    public partial class HuddleGuests : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "guests",
                table: "huddles",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "members_gone_at",
                table: "huddles",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "huddle_guest_links",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    huddle_id = table.Column<Guid>(type: "uuid", nullable: false),
                    token_hash = table.Column<byte[]>(type: "bytea", maxLength: 32, nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    withdrawn_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_huddle_guest_links", x => x.id);
                    table.ForeignKey(
                        name: "FK_huddle_guest_links_huddles_huddle_id",
                        column: x => x.huddle_id,
                        principalTable: "huddles",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_huddle_guest_links_users_created_by",
                        column: x => x.created_by,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.AddCheckConstraint(
                name: "ck_huddles_guests",
                table: "huddles",
                sql: "guests >= 0");

            migrationBuilder.CreateIndex(
                name: "IX_huddle_guest_links_created_by",
                table: "huddle_guest_links",
                column: "created_by");

            migrationBuilder.CreateIndex(
                name: "IX_huddle_guest_links_huddle_id",
                table: "huddle_guest_links",
                column: "huddle_id");

            migrationBuilder.CreateIndex(
                name: "IX_huddle_guest_links_token_hash",
                table: "huddle_guest_links",
                column: "token_hash",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "huddle_guest_links");

            migrationBuilder.DropCheckConstraint(
                name: "ck_huddles_guests",
                table: "huddles");

            migrationBuilder.DropColumn(
                name: "guests",
                table: "huddles");

            migrationBuilder.DropColumn(
                name: "members_gone_at",
                table: "huddles");
        }
    }
}
