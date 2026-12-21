using ClinicBot.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ClinicBot.Infrastructure.Persistence.Configurations;

public sealed class PatientConfiguration : IEntityTypeConfiguration<Patient>
{
    public void Configure(EntityTypeBuilder<Patient> builder)
    {
        builder.ToTable("patients");

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();

        builder.Property(x => x.UserId).IsRequired();
        builder.Property(x => x.WaId).HasMaxLength(20);
        builder.Property(x => x.Username);
        builder.Property(x => x.ProfileName);
        builder.Property(x => x.PreferredLanguage)
            .IsRequired()
            .HasMaxLength(2)
            .IsFixedLength()
            .HasDefaultValue("ar");
        builder.Property(x => x.FirstSeenAt).IsRequired();
        builder.Property(x => x.LastSeenAt).IsRequired();

        // Patient is keyed on user_id (DATA_MODEL 2.4, amended 2026-12-21).
        builder.HasIndex(x => new { x.ClinicId, x.UserId }, "ux_patients_clinic_user_id")
            .IsUnique()
            .HasDatabaseName("ux_patients_clinic_user_id");
        builder.HasIndex(x => x.UserId, "ix_patients_user_id").HasDatabaseName("ix_patients_user_id");
        builder.HasIndex(x => x.WaId, "ix_patients_wa_id")
            .HasFilter("wa_id IS NOT NULL")
            .HasDatabaseName("ix_patients_wa_id");

        builder.HasOne<Clinic>()
            .WithMany()
            .HasForeignKey(x => x.ClinicId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
