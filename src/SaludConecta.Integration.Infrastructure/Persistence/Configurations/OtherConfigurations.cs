using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SaludConecta.Integration.Domain.Documents;
using SaludConecta.Integration.Domain.Sources;
using SaludConecta.Integration.Domain.Sync;

namespace SaludConecta.Integration.Infrastructure.Persistence.Configurations;

internal sealed class ClinicalSourceConfiguration : IEntityTypeConfiguration<ClinicalSource>
{
    public void Configure(EntityTypeBuilder<ClinicalSource> builder)
    {
        builder.HasKey(source => new { source.NetworkId, source.Id });
        builder.Property(source => source.Id).HasMaxLength(64);
        builder.Property(source => source.NetworkId).HasMaxLength(64);
        builder.Property(source => source.Name).HasMaxLength(200).IsRequired();
        builder.Property(source => source.BaseUrl).HasMaxLength(500).IsRequired();
    }
}

internal sealed class DocumentContentConfiguration : IEntityTypeConfiguration<DocumentContent>
{
    public void Configure(EntityTypeBuilder<DocumentContent> builder)
    {
        builder.HasKey(document => document.Id);
        builder.Property(document => document.Id).ValueGeneratedNever();
        builder.Property(document => document.NetworkId).HasMaxLength(64).IsRequired();
        builder.Property(document => document.SourceId).HasMaxLength(64).IsRequired();
        builder.Property(document => document.FhirId).HasMaxLength(128).IsRequired();
        builder.Property(document => document.DocumentKey).HasMaxLength(128);
        builder.Property(document => document.RelatesToDocumentKey).HasMaxLength(128);
        builder.Property(document => document.DocumentType).HasConversion<string>().HasMaxLength(32);
        builder.Property(document => document.ContentType).HasMaxLength(100);
        builder.Property(document => document.StorageLocation).HasMaxLength(500);
        builder.Property(document => document.ContentHash).HasMaxLength(64);
        builder.Property(document => document.Status).HasConversion<string>().HasMaxLength(16);
        builder.HasIndex(document => document.DocumentId).IsUnique();
        builder.HasIndex(document => new { document.PatientId, document.DocumentKey });
        builder.HasIndex(document => new { document.PatientId, document.RelatesToDocumentKey });
    }
}

internal sealed class SyncSubscriptionConfiguration : IEntityTypeConfiguration<SyncSubscription>
{
    public void Configure(EntityTypeBuilder<SyncSubscription> builder)
    {
        builder.HasKey(subscription => new { subscription.NetworkId, subscription.PatientId });
        builder.Property(subscription => subscription.NetworkId).HasMaxLength(64);
        builder.HasIndex(subscription => subscription.ValidUntil);
    }
}

internal sealed class OutboxMessageConfiguration : IEntityTypeConfiguration<OutboxMessage>
{
    public void Configure(EntityTypeBuilder<OutboxMessage> builder)
    {
        builder.HasKey(message => message.Id);
        builder.Property(message => message.Id).ValueGeneratedNever();
        builder.Property(message => message.NetworkId).HasMaxLength(64).IsRequired();
        builder.Property(message => message.EventType).HasMaxLength(100).IsRequired();
        builder.Property(message => message.RoutingKey).HasMaxLength(100).IsRequired();
        builder.Property(message => message.Envelope).HasColumnType("jsonb").IsRequired();
        builder.Property(message => message.CorrelationId).HasMaxLength(128);
        builder.Property(message => message.LastError).HasMaxLength(500);
        builder.HasIndex(message => message.OccurredAt).HasFilter("processed_at IS NULL").HasDatabaseName("ix_outbox_messages_pending");
    }
}

internal sealed class InboxMessageConfiguration : IEntityTypeConfiguration<InboxMessage>
{
    public void Configure(EntityTypeBuilder<InboxMessage> builder)
    {
        builder.HasKey(message => message.EventId);
        builder.Property(message => message.EventId).ValueGeneratedNever();
        builder.Property(message => message.NetworkId).HasMaxLength(64).IsRequired();
        builder.Property(message => message.EventType).HasMaxLength(100).IsRequired();
    }
}
