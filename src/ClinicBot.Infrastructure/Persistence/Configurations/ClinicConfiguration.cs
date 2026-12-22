using ClinicBot.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ClinicBot.Infrastructure.Persistence.Configurations;

public sealed class ClinicConfiguration : IEntityTypeConfiguration<Clinic>
{
    public void Configure(EntityTypeBuilder<Clinic> builder)
    {
        builder.ToTable("clinics");

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();

        builder.Property(x => x.Slug).IsRequired();
        builder.Property(x => x.NameAr).IsRequired();
        builder.Property(x => x.NameEn).IsRequired();
        builder.Property(x => x.Timezone).IsRequired();
        builder.Property(x => x.Currency).IsRequired().HasMaxLength(3).IsFixedLength();
        builder.Property(x => x.PhoneDisplay).IsRequired();
        builder.Property(x => x.AddressAr).IsRequired();
        builder.Property(x => x.AddressEn).IsRequired();
        builder.Property(x => x.SlotMinutes).IsRequired().HasDefaultValue(30);
        builder.Property(x => x.BookingHorizonDays).IsRequired().HasDefaultValue(7);
        builder.Property(x => x.MinLeadMinutes).IsRequired().HasDefaultValue(120);
        builder.Property(x => x.ReminderOffsetMinutes).IsRequired().HasDefaultValue(1440);
        builder.Property(x => x.AcceptedInsurers).HasColumnType("text[]").IsRequired().HasDefaultValueSql("'{}'");
        builder.Property(x => x.GoogleReviewLink);
        builder.Property(x => x.IsDemo).IsRequired().HasDefaultValue(true);
        builder.Property(x => x.CreatedAt).IsRequired();

        builder.HasIndex(x => x.Slug, "ux_clinics_slug").IsUnique().HasDatabaseName("ux_clinics_slug");
    }
}
