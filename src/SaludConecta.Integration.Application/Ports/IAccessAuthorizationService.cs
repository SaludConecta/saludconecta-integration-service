namespace SaludConecta.Integration.Application.Ports;

/// <summary>Consent &amp; Traceability: authorization check and access audit.</summary>
public interface IAccessAuthorizationService
{
    /// <summary>Throws <see cref="Errors.DependencyUnavailableException"/> when C&amp;T cannot answer.</summary>
    Task<AuthorizationDecision> CheckAsync(AuthorizationCheck check, CancellationToken cancellationToken);

    /// <summary>
    /// Records the access. Returns only when C&amp;T confirmed the record (201); otherwise throws
    /// <see cref="Errors.DependencyUnavailableException"/> and the operation must be rejected.
    /// </summary>
    Task<Guid> RecordAccessAsync(AccessRecord record, CancellationToken cancellationToken);
}

public sealed record AuthorizationCheck(Guid ActorId, string Role, Guid PatientId, string Category);

public sealed record AuthorizationDecision(
    bool IsGranted,
    string? LegalBasis,
    Guid? ConsentId,
    Guid? EmergencyAccessId,
    string? DenialReason);

public sealed record AccessRecord(
    Guid ActorId,
    string Role,
    Guid PatientId,
    string Category,
    string ResourceDescription,
    IReadOnlyList<string> ResourceIds,
    string LegalBasis,
    Guid? ConsentId,
    Guid? EmergencyAccessId);
