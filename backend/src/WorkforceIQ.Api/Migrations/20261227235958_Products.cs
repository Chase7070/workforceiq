using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace WorkforceIQ.Api.Migrations
{
    /// <inheritdoc />
    public partial class Products : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RenameColumn(
                name: "PropertyAddress",
                table: "Quotes",
                newName: "InsuredItem");

            migrationBuilder.RenameColumn(
                name: "PropertyAddress",
                table: "Policies",
                newName: "InsuredItem");

            migrationBuilder.AddColumn<bool>(
                name: "Alarm",
                table: "Quotes",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "BusinessUse",
                table: "Quotes",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "Modified",
                table: "Quotes",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "ParkedOnStreet",
                table: "Quotes",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "Product",
                table: "Quotes",
                type: "character varying(40)",
                maxLength: 40,
                nullable: false,
                defaultValue: "House");

            migrationBuilder.AddColumn<int>(
                name: "YoungestDriver",
                table: "Quotes",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Product",
                table: "Policies",
                type: "character varying(40)",
                maxLength: 40,
                nullable: false,
                defaultValue: "House");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Alarm",
                table: "Quotes");

            migrationBuilder.DropColumn(
                name: "BusinessUse",
                table: "Quotes");

            migrationBuilder.DropColumn(
                name: "Modified",
                table: "Quotes");

            migrationBuilder.DropColumn(
                name: "ParkedOnStreet",
                table: "Quotes");

            migrationBuilder.DropColumn(
                name: "Product",
                table: "Quotes");

            migrationBuilder.DropColumn(
                name: "YoungestDriver",
                table: "Quotes");

            migrationBuilder.DropColumn(
                name: "Product",
                table: "Policies");

            migrationBuilder.RenameColumn(
                name: "InsuredItem",
                table: "Quotes",
                newName: "PropertyAddress");

            migrationBuilder.RenameColumn(
                name: "InsuredItem",
                table: "Policies",
                newName: "PropertyAddress");
        }
    }
}
