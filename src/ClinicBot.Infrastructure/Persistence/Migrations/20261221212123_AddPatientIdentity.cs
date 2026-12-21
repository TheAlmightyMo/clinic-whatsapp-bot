using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ClinicBot.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPatientIdentity : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_patients_wa_id",
                table: "patients");

            migrationBuilder.DropIndex(
                name: "ux_patients_clinic_wa_id",
                table: "patients");

            migrationBuilder.AlterColumn<string>(
                name: "wa_id",
                table: "patients",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(20)",
                oldMaxLength: 20);

            migrationBuilder.AddColumn<string>(
                name: "user_id",
                table: "patients",
                type: "text",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "username",
                table: "patients",
                type: "text",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_patients_user_id",
                table: "patients",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "ix_patients_wa_id",
                table: "patients",
                column: "wa_id",
                filter: "wa_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ux_patients_clinic_user_id",
                table: "patients",
                columns: new[] { "clinic_id", "user_id" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_patients_user_id",
                table: "patients");

            migrationBuilder.DropIndex(
                name: "ix_patients_wa_id",
                table: "patients");

            migrationBuilder.DropIndex(
                name: "ux_patients_clinic_user_id",
                table: "patients");

            migrationBuilder.DropColumn(
                name: "user_id",
                table: "patients");

            migrationBuilder.DropColumn(
                name: "username",
                table: "patients");

            migrationBuilder.AlterColumn<string>(
                name: "wa_id",
                table: "patients",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "character varying(20)",
                oldMaxLength: 20,
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_patients_wa_id",
                table: "patients",
                column: "wa_id");

            migrationBuilder.CreateIndex(
                name: "ux_patients_clinic_wa_id",
                table: "patients",
                columns: new[] { "clinic_id", "wa_id" },
                unique: true);
        }
    }
}
