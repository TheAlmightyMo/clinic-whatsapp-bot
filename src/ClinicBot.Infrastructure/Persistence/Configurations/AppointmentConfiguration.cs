using ClinicBot.Domain.Entities;
using ClinicBot.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ClinicBot.Infrastructure.Persistence.Configurations;

public sealed class AppointmentConfiguration : IEntityTypeConfiguration<Appointment>
{
    public void Configure(EntityTypeBuilder<Appointment> builder)
    {
        builder.ToTable("appointments");

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();

        builder.Property(x => x.BookingNumber).IsRequired();
        builder.Property(x => x.StartsAt).IsRequired();
        builder.Property(x => x.EndsAt).IsRequired();

        builder.Property(x => x.Status)
            .IsRequired()
            .HasConversion(new SnakeCaseEnumConverter<AppointmentStatus>())
            .HasDefaultValueSql("'booked'")
            .HasSentinel(AppointmentStatus.Booked);

        builder.Property(x => x.PriceAmount).IsRequired().HasPrecision(10, 2);
        builder.Property(x => x.Currency).IsRequired().HasMaxLength(3).IsFixedLength();
        builder.Property(x => x.GoogleEventId);

        builder.Property(x => x.CalendarSync)
            .IsRequired()
            .HasConversion(new SnakeCaseEnumConverter<CalendarSync>())
            .HasDefaultValueSql("'pending'")
            .HasSentinel(CalendarSync.Pending);

        builder.Property(x => x.CalendarError);
        builder.Property(x => x.ReminderSentAt);
        builder.Property(x => x.CreatedAt).IsRequired();
        builder.Property(x => x.UpdatedAt).IsRequired();

        builder.HasIndex(x => new { x.ClinicId, x.BookingNumber }, "ux_appointments_clinic_booking_number")
            .IsUnique()
            .HasDatabaseName("ux_appointments_clinic_booking_number");

        // Prevents double booking the same slot — the truth lives in the database.
        builder.HasIndex(x => new { x.ClinicId, x.StartsAt }, "ux_appointments_clinic_start_booked")
            .IsUnique()
            .HasFilter("status = 'booked'")
            .HasDatabaseName("ux_appointments_clinic_start_booked");

        // Query for upcoming bookings.
        builder.HasIndex(x => new { x.ClinicId, x.StartsAt }, "ix_appointments_clinic_start")
            .HasDatabaseName("ix_appointments_clinic_start");

        builder.HasOne<Clinic>()
            .WithMany()
            .HasForeignKey(x => x.ClinicId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Patient>()
            .WithMany()
            .HasForeignKey(x => x.PatientId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Conversation>()
            .WithMany()
            .HasForeignKey(x => x.ConversationId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Service>()
            .WithMany()
            .HasForeignKey(x => x.ServiceId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
