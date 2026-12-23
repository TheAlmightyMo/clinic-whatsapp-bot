using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ClinicBot.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddBookingNumberSequence : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateSequence(
                name: "booking_number_seq",
                startValue: 1003L);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropSequence(
                name: "booking_number_seq");
        }
    }
}
