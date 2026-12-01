using System.ComponentModel.DataAnnotations;
using System.Text.Json;

namespace SaludConecta.Integration.Interfaces.Resources;

public sealed class CreateIntegrationRunResource
{
    [Required]
    public Guid? PatientId { get; init; }
}

public sealed record IntegrationRunResource(
    Guid RunId,
    Guid PatientId,
    string Trigger,
    string Status,
    string Coverage,
    DateTimeOffset StartedAt,
    DateTimeOffset? FinishedAt);

public sealed record SourceResultResource(
    string SourceId,
    string Name,
    string Status,
    int ResourceCount,
    DateTimeOffset? FinishedAt,
    string? ErrorCode);

public sealed record SourceCoverageResource(string SourceId, string Name, string Status, DateTimeOffset? LastUpdatedAt);

public sealed record CoverageResource(string Status, DateTimeOffset? LastUpdatedAt, IReadOnlyList<SourceCoverageResource> Sources);

public sealed record IntegrationStatusResource(Guid PatientId, Guid? LastRunId, CoverageResource Coverage);

public sealed record SourceKeyResource(string SourceId, string FhirId, string VersionId);

public sealed record ProvenanceResource(
    string SourceId,
    string? EstablishmentId,
    string EstablishmentName,
    DateTimeOffset? RecordedAt,
    string? Author,
    string ValidationStatus);

public sealed record IntegratedResourceResource(
    Guid ResourceId,
    string ResourceType,
    SourceKeyResource SourceKey,
    ProvenanceResource Provenance,
    JsonElement Content,
    string ContentHash,
    DateTimeOffset IntegratedAt);
