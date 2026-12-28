using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace WorkforceIQ.Api.Migrations
{
    /// <inheritdoc />
    public partial class CustomersAndQuotes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateSequence<int>(
                name: "policy_number");

            migrationBuilder.CreateSequence<int>(
                name: "quote_number");

            migrationBuilder.AddColumn<string>(
                name: "CancelReason",
                table: "Policies",
                type: "text",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "CancelledAt",
                table: "Policies",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "Refund",
                table: "Policies",
                type: "numeric(14,2)",
                precision: 14,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "RenewsId",
                table: "Policies",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "RequestId",
                table: "Customers",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Version",
                table: "Customers",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<int>(
                name: "CustomerId",
                table: "Audit",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "PolicyVersion",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    PolicyId = table.Column<int>(type: "integer", nullable: false),
                    Number = table.Column<int>(type: "integer", nullable: false),
                    From = table.Column<DateOnly>(type: "date", nullable: false),
                    SumInsured = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    Excess = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    Premium = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    Conditions = table.Column<string>(type: "text", nullable: false),
                    QuoteId = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PolicyVersion", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PolicyVersion_Policies_PolicyId",
                        column: x => x.PolicyId,
                        principalTable: "Policies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Quotes",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Reference = table.Column<string>(type: "text", nullable: false),
                    RequestId = table.Column<Guid>(type: "uuid", nullable: false),
                    Kind = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    CustomerId = table.Column<int>(type: "integer", nullable: false),
                    PolicyId = table.Column<int>(type: "integer", nullable: true),
                    BasedOnVersion = table.Column<int>(type: "integer", nullable: true),
                    PropertyAddress = table.Column<string>(type: "text", nullable: false),
                    YearBuilt = table.Column<int>(type: "integer", nullable: false),
                    Construction = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    FloodRisk = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Occupancy = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    DeclaredClaims = table.Column<int>(type: "integer", nullable: false),
                    KnownClaims = table.Column<int>(type: "integer", nullable: false),
                    SumInsured = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    Excess = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    StartsOn = table.Column<DateOnly>(type: "date", nullable: false),
                    EndsOn = table.Column<DateOnly>(type: "date", nullable: false),
                    Premium = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    Adjustment = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: true),
                    Loading = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    Conditions = table.Column<string>(type: "text", nullable: false),
                    ReferralReasons = table.Column<List<string>>(type: "text[]", nullable: false),
                    Status = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    PreparedById = table.Column<int>(type: "integer", nullable: false),
                    PreparedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    DecidedById = table.Column<int>(type: "integer", nullable: true),
                    DecidedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    DecisionReason = table.Column<string>(type: "text", nullable: false),
                    DelegationReference = table.Column<string>(type: "text", nullable: false),
                    ValidUntil = table.Column<DateOnly>(type: "date", nullable: true),
                    AcceptedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ClosingNote = table.Column<string>(type: "text", nullable: false),
                    Lines = table.Column<string>(type: "jsonb", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Quotes", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Quotes_Customers_CustomerId",
                        column: x => x.CustomerId,
                        principalTable: "Customers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Quotes_Employees_DecidedById",
                        column: x => x.DecidedById,
                        principalTable: "Employees",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Quotes_Employees_PreparedById",
                        column: x => x.PreparedById,
                        principalTable: "Employees",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Quotes_Policies_PolicyId",
                        column: x => x.PolicyId,
                        principalTable: "Policies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Policies_RenewsId",
                table: "Policies",
                column: "RenewsId");

            migrationBuilder.AddCheckConstraint(
                name: "ck_policy_period",
                table: "Policies",
                sql: "\"EndsOn\" >= \"StartsOn\"");

            migrationBuilder.CreateIndex(
                name: "IX_Customers_RequestId",
                table: "Customers",
                column: "RequestId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Audit_CustomerId",
                table: "Audit",
                column: "CustomerId");

            migrationBuilder.CreateIndex(
                name: "IX_PolicyVersion_PolicyId_Number",
                table: "PolicyVersion",
                columns: new[] { "PolicyId", "Number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Quotes_CustomerId",
                table: "Quotes",
                column: "CustomerId");

            migrationBuilder.CreateIndex(
                name: "IX_Quotes_DecidedById",
                table: "Quotes",
                column: "DecidedById");

            migrationBuilder.CreateIndex(
                name: "IX_Quotes_PolicyId",
                table: "Quotes",
                column: "PolicyId");

            migrationBuilder.CreateIndex(
                name: "IX_Quotes_PreparedById",
                table: "Quotes",
                column: "PreparedById");

            migrationBuilder.CreateIndex(
                name: "IX_Quotes_Reference",
                table: "Quotes",
                column: "Reference",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Quotes_RequestId",
                table: "Quotes",
                column: "RequestId",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_Policies_Policies_RenewsId",
                table: "Policies",
                column: "RenewsId",
                principalTable: "Policies",
                principalColumn: "Id");

            // The preset policies become version 1 of themselves before the old columns go.
            migrationBuilder.Sql("""
                insert into "PolicyVersion" ("PolicyId", "Number", "From", "SumInsured", "Excess", "Premium", "Conditions")
                select "Id", 1, "StartsOn", "SumInsured", "Excess", round(300 + "SumInsured" * 0.0012, 2), '' from "Policies";
                """);

            migrationBuilder.DropColumn(
                name: "Excess",
                table: "Policies");

            migrationBuilder.DropColumn(
                name: "SumInsured",
                table: "Policies");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Policies_Policies_RenewsId",
                table: "Policies");

            migrationBuilder.DropTable(
                name: "PolicyVersion");

            migrationBuilder.DropTable(
                name: "Quotes");

            migrationBuilder.DropIndex(
                name: "IX_Policies_RenewsId",
                table: "Policies");

            migrationBuilder.DropCheckConstraint(
                name: "ck_policy_period",
                table: "Policies");

            migrationBuilder.DropIndex(
                name: "IX_Customers_RequestId",
                table: "Customers");

            migrationBuilder.DropIndex(
                name: "IX_Audit_CustomerId",
                table: "Audit");

            migrationBuilder.DropColumn(
                name: "CancelReason",
                table: "Policies");

            migrationBuilder.DropColumn(
                name: "CancelledAt",
                table: "Policies");

            migrationBuilder.DropColumn(
                name: "Refund",
                table: "Policies");

            migrationBuilder.DropColumn(
                name: "RenewsId",
                table: "Policies");

            migrationBuilder.DropColumn(
                name: "RequestId",
                table: "Customers");

            migrationBuilder.DropColumn(
                name: "Version",
                table: "Customers");

            migrationBuilder.DropColumn(
                name: "CustomerId",
                table: "Audit");

            migrationBuilder.DropSequence(
                name: "policy_number");

            migrationBuilder.DropSequence(
                name: "quote_number");

            migrationBuilder.AddColumn<decimal>(
                name: "Excess",
                table: "Policies",
                type: "numeric(14,2)",
                precision: 14,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "SumInsured",
                table: "Policies",
                type: "numeric(14,2)",
                precision: 14,
                scale: 2,
                nullable: false,
                defaultValue: 0m);
        }
    }
}
