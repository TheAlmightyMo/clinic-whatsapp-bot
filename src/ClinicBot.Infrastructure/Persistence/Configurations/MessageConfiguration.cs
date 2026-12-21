using ClinicBot.Domain.Entities;
using ClinicBot.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ClinicBot.Infrastructure.Persistence.Configurations;

public sealed class MessageConfiguration : IEntityTypeConfiguration<Message>
{
    public void Configure(EntityTypeBuilder<Message> builder)
    {
        builder.ToTable("messages");

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();

        // DATA_MODEL.md types direction as char(2), but the value "out" is three
        // characters; stored as text so both "in" and "out" fit. (Flagged.)
        builder.Property(x => x.Direction)
            .IsRequired()
            .HasConversion(new SnakeCaseEnumConverter<MessageDirection>());

        builder.Property(x => x.WaMessageId);

        builder.Property(x => x.Type)
            .IsRequired()
            .HasConversion(new SnakeCaseEnumConverter<MessageType>());

        builder.Property(x => x.Body);
        builder.Property(x => x.Payload).HasColumnType("jsonb");

        builder.Property(x => x.DeliveryStatus)
            .IsRequired()
            .HasConversion(new SnakeCaseEnumConverter<DeliveryStatus>())
            .HasDefaultValueSql("'queued'")
            .HasSentinel(DeliveryStatus.Queued);

        builder.Property(x => x.ErrorCode);

        builder.Property(x => x.SentBy)
            .IsRequired()
            .HasConversion(new SnakeCaseEnumConverter<SentBy>())
            .HasDefaultValueSql("'bot'")
            .HasSentinel(SentBy.Bot);

        builder.Property(x => x.CreatedAt).IsRequired();

        builder.HasIndex(x => x.WaMessageId, "ux_messages_wa_message_id")
            .IsUnique()
            .HasFilter("wa_message_id IS NOT NULL")
            .HasDatabaseName("ux_messages_wa_message_id");

        builder.HasIndex(x => new { x.ConversationId, x.CreatedAt }, "ix_messages_conversation_created")
            .HasDatabaseName("ix_messages_conversation_created");

        builder.HasOne<Conversation>()
            .WithMany()
            .HasForeignKey(x => x.ConversationId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
