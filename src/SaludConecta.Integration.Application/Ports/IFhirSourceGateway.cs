using SaludConecta.Integration.Domain.Documents;
using SaludConecta.Integration.Domain.Patients;
using SaludConecta.Integration.Domain.Resources;
using SaludConecta.Integration.Domain.Sources;

namespace SaludConecta.Integration.Application.Ports;

/// <summary>
/// Read-only access to a FHIR R4 source (CON18). Implementations never throw for source failures:
/// they report them through <see cref="SourceFetchStatus"/>.
/// </summary>
public interface IFhirSourceGateway
{
    /// <summary>Searches the patient by identifier and reads every resource of the matching patients.</summary>
    Task<SourceFetchResult> FetchPatientRecordAsync(ClinicalSource source, PatientIdentity identity, CancellationToken cancellationToken);

    /// <summary>Reads one resource again (used to repair a copy whose hash no longer matches).</summary>
    Task<SourceResourceFetchResult> FetchResourceAsync(ClinicalSource source, ClinicalResourceType resourceType, string fhirId, CancellationToken cancellationToken);

    /// <summary>Downloads the content of a DocumentReference (inline data or attachment URL).</summary>
    Task<DocumentFetchResult> FetchDocumentContentAsync(ClinicalSource source, string documentReferenceFhirId, CancellationToken cancellationToken);
}

public enum SourceFetchStatus
{
    Responded,

    /// <summary>Timeout, connection failure, 5xx or open circuit breaker.</summary>
    Unavailable,

    /// <summary>The source answered but the answer could not be used (4xx, invalid content).</summary>
    Error
}

public sealed record SourceFetchResult(
    SourceFetchStatus Status,
    string? ErrorCode,
    IReadOnlyList<SourcePatient> Patients,
    IReadOnlyList<SourceResource> Resources)
{
    public static SourceFetchResult Responded(IReadOnlyList<SourcePatient> patients, IReadOnlyList<SourceResource> resources) =>
        new(SourceFetchStatus.Responded, null, patients, resources);

    public static SourceFetchResult Failed(SourceFetchStatus status, string errorCode) =>
        new(status, errorCode, [], []);
}

/// <summary>A Patient resource returned by the source, with only its identifiers (no demographics).</summary>
public sealed record SourcePatient(string FhirId, IReadOnlyList<PatientIdentifier> Identifiers);

/// <summary>
/// A resource read from the source. <see cref="Normalized"/> is null for resource types outside the MVP scope,
/// which are skipped (TS005 E02).
/// </summary>
public sealed record SourceResource(
    string FhirResourceType,
    string FhirId,
    string VersionId,
    string? PatientFhirId,
    NormalizedResource? Normalized);

public sealed record NormalizedResource(
    ClinicalResourceType ResourceType,
    string ContentJson,
    Provenance Provenance,
    NormalizedDocument? Document);

/// <summary>Document metadata needed to store its content and to link referral and counter-referral.</summary>
public sealed record NormalizedDocument(
    string? DocumentKey,
    string? RelatesToDocumentKey,
    ClinicalDocumentType? DocumentType,
    string? ContentType,
    string? AttachmentUrl,
    byte[]? InlineData);

public sealed record SourceResourceFetchResult(SourceFetchStatus Status, string? ErrorCode, SourceResource? Resource);

public sealed record DocumentFetchResult(SourceFetchStatus Status, string? ErrorCode, byte[]? Content, string? ContentType)
{
    public static DocumentFetchResult Retrieved(byte[] content, string contentType) => new(SourceFetchStatus.Responded, null, content, contentType);

    public static DocumentFetchResult Failed(SourceFetchStatus status, string errorCode) => new(status, errorCode, null, null);
}
