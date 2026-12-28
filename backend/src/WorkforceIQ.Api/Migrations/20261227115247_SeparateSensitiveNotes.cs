using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace WorkforceIQ.Api.Migrations
{
    /// <inheritdoc />
    public partial class SeparateSensitiveNotes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "EscalationReason",
                table: "Payments",
                type: "text",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "PrivateDetail",
                table: "Audit",
                type: "text",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "PrivateTo",
                table: "Audit",
                type: "character varying(40)",
                maxLength: 40,
                nullable: false,
                defaultValue: "Nobody");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "EscalationReason",
                table: "Payments");

            migrationBuilder.DropColumn(
                name: "PrivateDetail",
                table: "Audit");

            migrationBuilder.DropColumn(
                name: "PrivateTo",
                table: "Audit");
        }
    }
}
