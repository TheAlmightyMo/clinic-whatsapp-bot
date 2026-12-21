using ClinicBot.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ClinicBot.Infrastructure.Persistence.Configurations;

public sealed class ReminderOutboxConfiguration : IEntityTypeConfiguration<ReminderOutbox>
{
    public void Configure(EntityTypeBuilder<ReminderOutbox> builder)
    {
        builder.ToTable("reminder_outbox");

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();

        builder.Property(x => x.AppointmentId).IsRequired();
        builder.Property(x => x.DueAt).IsRequired();
        builder.Property(x => x.Attempts).IsRequired().HasDefaultValue(0);
        builder.Property(x => x.LastError);
        builder.Property(x => x.ProcessedAt);
        builder.Property(x => x.CreatedAt).IsRequired();

        // One reminder per appointment.
        builder.HasIndex(x => x.AppointmentId, "ux_reminder_outbox_appointment")
            .IsUnique()
            .HasDatabaseName("ux_reminder_outbox_appointment");

        // Worker scan for due, unprocessed reminders.
        builder.HasIndex(x => x.DueAt, "ix_reminder_outbox_due_unprocessed")
            .HasFilter("processed_at IS NULL")
            .HasDatabaseName("ix_reminder_outbox_due_unprocessed");

        builder.HasOne<Appointment>()
            .WithMany()
            .HasForeignKey(x => x.AppointmentId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
