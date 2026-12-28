using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Meety.Nexus.Server.Storage.Migrations
{
    /// <inheritdoc />
    public partial class LinkPreviewsAndTextFiles : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "text_language",
                table: "attachments",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "link_previews",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    url = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: false),
                    url_hash = table.Column<byte[]>(type: "bytea", maxLength: 32, nullable: false),
                    state = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    attempts = table.Column<int>(type: "integer", nullable: false),
                    site = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    title = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    description = table.Column<string>(type: "character varying(600)", maxLength: 600, nullable: true),
                    image_type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    image_width = table.Column<int>(type: "integer", nullable: true),
                    image_height = table.Column<int>(type: "integer", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    fetched_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_link_previews", x => x.id);
                    table.CheckConstraint("ck_link_previews_state", "state IN ('pending', 'ready', 'empty', 'failed')");
                });

            migrationBuilder.CreateTable(
                name: "link_preview_images",
                columns: table => new
                {
                    preview_id = table.Column<Guid>(type: "uuid", nullable: false),
                    content = table.Column<byte[]>(type: "bytea", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_link_preview_images", x => x.preview_id);
                    table.ForeignKey(
                        name: "FK_link_preview_images_link_previews_preview_id",
                        column: x => x.preview_id,
                        principalTable: "link_previews",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "message_links",
                columns: table => new
                {
                    message_id = table.Column<Guid>(type: "uuid", nullable: false),
                    position = table.Column<int>(type: "integer", nullable: false),
                    preview_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_message_links", x => new { x.message_id, x.position });
                    table.ForeignKey(
                        name: "FK_message_links_link_previews_preview_id",
                        column: x => x.preview_id,
                        principalTable: "link_previews",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_message_links_messages_message_id",
                        column: x => x.message_id,
                        principalTable: "messages",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_link_previews_state_created_at",
                table: "link_previews",
                columns: new[] { "state", "created_at" });

            migrationBuilder.CreateIndex(
                name: "IX_link_previews_url_hash",
                table: "link_previews",
                column: "url_hash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_message_links_preview_id",
                table: "message_links",
                column: "preview_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "link_preview_images");

            migrationBuilder.DropTable(
                name: "message_links");

            migrationBuilder.DropTable(
                name: "link_previews");

            migrationBuilder.DropColumn(
                name: "text_language",
                table: "attachments");
        }
    }
}
