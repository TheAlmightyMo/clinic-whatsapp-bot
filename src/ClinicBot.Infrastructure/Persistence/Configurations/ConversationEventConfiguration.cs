using ClinicBot.Domain.Entities;
using ClinicBot.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ClinicBot.Infrastructure.Persistence.Configurations;

public sealed class ConversationEventConfiguration : IEntityTypeConfiguration<ConversationEvent>
{
    public void Configure(EntityTypeBuilder<ConversationEvent> builder)
    {
        builder.ToTable("conversation_events");

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();

        builder.Property(x => x.Type)
            .IsRequired()
            .HasConversion(new SnakeCaseEnumConverter<ConversationEventType>());

        builder.Property(x => x.FromState);
        builder.Property(x => x.ToState);
        builder.Property(x => x.Detail).HasColumnType("jsonb");
        builder.Property(x => x.CreatedAt).IsRequired();

        builder.HasIndex(x => new { x.ConversationId, x.CreatedAt }, "ix_conversation_events_conversation_created")
            .HasDatabaseName("ix_conversation_events_conversation_created");

        builder.HasOne<Conversation>()
            .WithMany()
            .HasForeignKey(x => x.ConversationId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
