using SaludConecta.Integration.Domain.Patients;

namespace SaludConecta.Integration.Application.Ports;

/// <summary>Resolves the identity document of a patient (IAM <c>GET /internal/v1/users/{patientId}</c>).</summary>
public interface IPatientIdentityProvider
{
    /// <summary>
    /// Returns the identity, or null when the patient is unknown or has no identity document.
    /// Throws <see cref="Errors.DependencyUnavailableException"/> when IAM cannot answer.
    /// </summary>
    Task<PatientIdentity?> FindAsync(Guid patientId, CancellationToken cancellationToken);
}
