using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Meety.Nexus.Server.Storage.Migrations
{
    /// <inheritdoc />
    public partial class EndReason : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "end_reason",
                table: "calls",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_calls_end_reason",
                table: "calls",
                sql: "end_reason IS NULL OR (state = 'ended' AND end_reason IN ('hungup', 'meetingover', 'timelimit', 'other'))");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_calls_end_reason",
                table: "calls");

            migrationBuilder.DropColumn(
                name: "end_reason",
                table: "calls");
        }
    }
}
