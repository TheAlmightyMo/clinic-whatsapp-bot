using ClinicBot.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ClinicBot.Infrastructure.Persistence.Configurations;

public sealed class WorkingHourConfiguration : IEntityTypeConfiguration<WorkingHour>
{
    public void Configure(EntityTypeBuilder<WorkingHour> builder)
    {
        builder.ToTable("working_hours", t =>
        {
            t.HasCheckConstraint("ck_working_hours_day_of_week", "day_of_week BETWEEN 0 AND 6");
            t.HasCheckConstraint(
                "ck_working_hours_hours",
                "is_closed = true OR (opens_at IS NOT NULL AND closes_at IS NOT NULL AND closes_at > opens_at)");
        });

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();

        builder.Property(x => x.DayOfWeek).IsRequired();
        builder.Property(x => x.IsClosed).IsRequired().HasDefaultValue(false);
        builder.Property(x => x.OpensAt);
        builder.Property(x => x.ClosesAt);

        builder.HasIndex(x => new { x.ClinicId, x.DayOfWeek }, "ux_working_hours_clinic_day")
            .IsUnique()
            .HasDatabaseName("ux_working_hours_clinic_day");

        builder.HasOne<Clinic>()
            .WithMany()
            .HasForeignKey(x => x.ClinicId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
