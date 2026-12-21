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

        builder.Property(x => x.WaId).IsRequired().HasMaxLength(20);
        builder.Property(x => x.ProfileName);
        builder.Property(x => x.PreferredLanguage)
            .IsRequired()
            .HasMaxLength(2)
            .IsFixedLength()
            .HasDefaultValue("ar");
        builder.Property(x => x.FirstSeenAt).IsRequired();
        builder.Property(x => x.LastSeenAt).IsRequired();

        builder.HasIndex(x => new { x.ClinicId, x.WaId }, "ux_patients_clinic_wa_id")
            .IsUnique()
            .HasDatabaseName("ux_patients_clinic_wa_id");
        builder.HasIndex(x => x.WaId, "ix_patients_wa_id").HasDatabaseName("ix_patients_wa_id");

        builder.HasOne<Clinic>()
            .WithMany()
            .HasForeignKey(x => x.ClinicId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
