using ClinicBot.Domain.Entities;
using ClinicBot.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ClinicBot.Infrastructure.Persistence.Configurations;

public sealed class ConversationConfiguration : IEntityTypeConfiguration<Conversation>
{
    public void Configure(EntityTypeBuilder<Conversation> builder)
    {
        builder.ToTable("conversations");

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();

        // ConversationState is stored with its exact PascalCase name.
        builder.Property(x => x.State)
            .IsRequired()
            .HasConversion<string>()
            .HasDefaultValueSql("'New'")
            .HasSentinel(ConversationState.New);

        builder.Property(x => x.Language)
            .IsRequired()
            .HasMaxLength(2)
            .IsFixedLength()
            .HasDefaultValue("ar");

        builder.Property(x => x.Status)
            .IsRequired()
            .HasConversion(new SnakeCaseEnumConverter<ConversationStatus>())
            .HasDefaultValueSql("'bot'")
            .HasSentinel(ConversationStatus.Bot);

        builder.Property(x => x.HandoffReason)
            .HasConversion(new SnakeCaseEnumConverter<HandoffReason>());

        builder.Property(x => x.HandoffAt);
        builder.Property(x => x.UnknownStreak).IsRequired().HasDefaultValue(0);
        builder.Property(x => x.PendingServiceId);
        builder.Property(x => x.OfferedSlots).HasColumnType("jsonb");
        builder.Property(x => x.SlotRound).IsRequired().HasDefaultValue(0);
        builder.Property(x => x.LastInboundAt);
        builder.Property(x => x.LastOutboundAt);
        builder.Property(x => x.CreatedAt).IsRequired();
        builder.Property(x => x.UpdatedAt).IsRequired();

        // One open conversation per patient (partial unique index).
        builder.HasIndex(x => x.PatientId, "ux_conversations_open_per_patient")
            .IsUnique()
            .HasFilter("status <> 'closed'")
            .HasDatabaseName("ux_conversations_open_per_patient");

        // Dashboard list ordering.
        builder.HasIndex(x => new { x.ClinicId, x.Status, x.UpdatedAt }, "ix_conversations_clinic_status_updated")
            .IsDescending(false, false, true)
            .HasDatabaseName("ix_conversations_clinic_status_updated");

        builder.HasOne<Clinic>()
            .WithMany()
            .HasForeignKey(x => x.ClinicId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Patient>()
            .WithMany()
            .HasForeignKey(x => x.PatientId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Service>()
            .WithMany()
            .HasForeignKey(x => x.PendingServiceId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
