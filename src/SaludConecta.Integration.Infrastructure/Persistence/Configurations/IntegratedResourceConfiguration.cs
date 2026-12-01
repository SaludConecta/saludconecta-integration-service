using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SaludConecta.Integration.Domain.Resources;

namespace SaludConecta.Integration.Infrastructure.Persistence.Configurations;

internal sealed class IntegratedResourceConfiguration : IEntityTypeConfiguration<IntegratedResource>
{
    public void Configure(EntityTypeBuilder<IntegratedResource> builder)
    {
        builder.HasKey(resource => resource.Id);
        builder.Property(resource => resource.Id).ValueGeneratedNever();
        builder.Property(resource => resource.NetworkId).HasMaxLength(64).IsRequired();
        builder.Property(resource => resource.ResourceType).HasConversion<string>().HasMaxLength(32);
        builder.Property(resource => resource.Status).HasConversion<string>().HasMaxLength(16);
        builder.Property(resource => resource.Content).HasColumnType("jsonb").IsRequired();
        builder.Property(resource => resource.ContentHash).HasMaxLength(64).IsRequired();

        builder.OwnsOne(resource => resource.SourceKey, key =>
        {
            key.Property(value => value.SourceId).HasColumnName("source_id").HasMaxLength(64).IsRequired();
            key.Property(value => value.FhirId).HasColumnName("fhir_id").HasMaxLength(128).IsRequired();
            key.Property(value => value.VersionId).HasColumnName("version_id").HasMaxLength(64).IsRequired();
            key.HasIndex(value => new { value.SourceId, value.FhirId, value.VersionId }).IsUnique().HasDatabaseName("ux_integrated_resources_source_key");
            key.HasIndex(value => new { value.SourceId, value.FhirId }).HasDatabaseName("ix_integrated_resources_source_fhir_id");
        });
        builder.Navigation(resource => resource.SourceKey).IsRequired();

        builder.OwnsOne(resource => resource.Provenance, provenance =>
        {
            provenance.Property(value => value.SourceId).HasColumnName("provenance_source_id").HasMaxLength(64).IsRequired();
            provenance.Property(value => value.EstablishmentId).HasColumnName("provenance_establishment_id");
            provenance.Property(value => value.EstablishmentName).HasColumnName("provenance_establishment_name").HasMaxLength(200).IsRequired();
            provenance.Property(value => value.RecordedAt).HasColumnName("provenance_recorded_at");
            provenance.Property(value => value.Author).HasColumnName("provenance_author").HasMaxLength(200);
            provenance.Property(value => value.ValidationStatus).HasColumnName("provenance_validation_status").HasConversion<string>().HasMaxLength(16);
        });
        builder.Navigation(resource => resource.Provenance).IsRequired();

        builder.HasIndex(resource => new { resource.PatientId, resource.Status, resource.ResourceType });
    }
}
