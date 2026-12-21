using ClinicBot.Domain.Entities;
using ClinicBot.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ClinicBot.Infrastructure.Persistence.Configurations;

public sealed class WebhookEventConfiguration : IEntityTypeConfiguration<WebhookEvent>
{
    public void Configure(EntityTypeBuilder<WebhookEvent> builder)
    {
        builder.ToTable("webhook_events");

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();

        builder.Property(x => x.EventKey).IsRequired();

        builder.Property(x => x.Kind)
            .IsRequired()
            .HasConversion(new SnakeCaseEnumConverter<WebhookEventKind>());

        builder.Property(x => x.ReceivedAt).IsRequired();
        builder.Property(x => x.ProcessedAt);
        builder.Property(x => x.Error);
        builder.Property(x => x.Raw).HasColumnType("jsonb");

        builder.HasIndex(x => x.EventKey, "ux_webhook_events_event_key")
            .IsUnique()
            .HasDatabaseName("ux_webhook_events_event_key");
    }
}
