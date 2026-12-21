using ClinicBot.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ClinicBot.Infrastructure.Persistence.Configurations;

public sealed class ServiceConfiguration : IEntityTypeConfiguration<Service>
{
    public void Configure(EntityTypeBuilder<Service> builder)
    {
        builder.ToTable("services", t =>
        {
            t.HasCheckConstraint("ck_services_duration_minutes", "duration_minutes > 0");
            t.HasCheckConstraint("ck_services_price_amount", "price_amount >= 0");
        });

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();

        builder.Property(x => x.Code).IsRequired();
        builder.Property(x => x.NameAr).IsRequired();
        builder.Property(x => x.NameEn).IsRequired();
        builder.Property(x => x.DescriptionAr).IsRequired();
        builder.Property(x => x.DescriptionEn).IsRequired();
        builder.Property(x => x.DurationMinutes).IsRequired();
        builder.Property(x => x.PriceAmount).IsRequired().HasPrecision(10, 2);
        builder.Property(x => x.IsActive).IsRequired().HasDefaultValue(true);
        builder.Property(x => x.SortOrder).IsRequired().HasDefaultValue(0);
        builder.Property(x => x.CreatedAt).IsRequired();

        builder.HasIndex(x => new { x.ClinicId, x.Code }, "ux_services_clinic_code")
            .IsUnique()
            .HasDatabaseName("ux_services_clinic_code");

        builder.HasOne<Clinic>()
            .WithMany()
            .HasForeignKey(x => x.ClinicId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
