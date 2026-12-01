namespace SaludConecta.Integration.Domain.Resources;

/// <summary>Where a resource comes from: source, establishment, date, author and validation status.</summary>
public sealed record Provenance(
    string SourceId,
    Guid? EstablishmentId,
    string EstablishmentName,
    DateTimeOffset? RecordedAt,
    string? Author,
    ValidationStatus ValidationStatus);
