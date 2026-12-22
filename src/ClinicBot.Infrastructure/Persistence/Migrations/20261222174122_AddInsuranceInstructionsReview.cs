using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ClinicBot.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddInsuranceInstructionsReview : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "pre_instructions_ar",
                table: "services",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "pre_instructions_en",
                table: "services",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<List<string>>(
                name: "accepted_insurers",
                table: "clinics",
                type: "text[]",
                nullable: false,
                defaultValueSql: "'{}'");

            migrationBuilder.AddColumn<string>(
                name: "google_review_link",
                table: "clinics",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "review_requested_at",
                table: "appointments",
                type: "timestamp with time zone",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "pre_instructions_ar",
                table: "services");

            migrationBuilder.DropColumn(
                name: "pre_instructions_en",
                table: "services");

            migrationBuilder.DropColumn(
                name: "accepted_insurers",
                table: "clinics");

            migrationBuilder.DropColumn(
                name: "google_review_link",
                table: "clinics");

            migrationBuilder.DropColumn(
                name: "review_requested_at",
                table: "appointments");
        }
    }
}
