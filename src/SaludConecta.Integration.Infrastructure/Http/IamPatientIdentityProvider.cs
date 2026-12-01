using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.Logging;
using SaludConecta.Integration.Application.Errors;
using SaludConecta.Integration.Application.Ports;
using SaludConecta.Integration.Domain.Patients;

namespace SaludConecta.Integration.Infrastructure.Http;

/// <summary>
/// IAM <c>GET /internal/v1/users/{patientId}</c>. IAM accepts a patientId there; for a patient with an account the
/// response <c>userId</c> is the accountId, so only <c>patientId</c>, <c>documentType</c> and <c>documentNumber</c> are read.
/// </summary>
public sealed class IamPatientIdentityProvider(IHttpClientFactory httpClientFactory, ILogger<IamPatientIdentityProvider> logger) : IPatientIdentityProvider
{
    public const string HttpClientName = "iam";

    public async Task<PatientIdentity?> FindAsync(Guid patientId, CancellationToken cancellationToken)
    {
        HttpResponseMessage response;
        try
        {
            response = await httpClientFactory.CreateClient(HttpClientName).GetAsync($"internal/v1/users/{patientId}", cancellationToken);
        }
        catch (DependencyUnavailableException)
        {
            throw;
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            throw new DependencyUnavailableException("iam-service", "IAM did not respond.", exception);
        }

        using (response)
        {
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return null;
            }

            if (!response.IsSuccessStatusCode)
            {
                logger.LogError("IAM answered {StatusCode} when resolving patient {PatientId}", (int)response.StatusCode, patientId);
                throw new DependencyUnavailableException("iam-service", $"IAM answered {(int)response.StatusCode}.");
            }

            var user = await response.Content.ReadFromJsonAsync<InternalUser>(cancellationToken);
            if (user?.PatientId != patientId)
            {
                logger.LogWarning("IAM returned a different or missing patientId for patient {PatientId}", patientId);
                return null;
            }

            if (string.IsNullOrWhiteSpace(user.DocumentNumber) || ParseDocumentType(user.DocumentType) is not { } documentType)
            {
                logger.LogWarning("Patient {PatientId} has no usable identity document in IAM", patientId);
                return null;
            }

            return new PatientIdentity(patientId, documentType, user.DocumentNumber);
        }
    }

    private static DocumentType? ParseDocumentType(string? value) => value switch
    {
        "DNI" => DocumentType.Dni,
        "CE" => DocumentType.Ce,
        "PASSPORT" => DocumentType.Passport,
        _ => null
    };

    private sealed record InternalUser(Guid? PatientId, string? DocumentType, string? DocumentNumber, bool? HasAccount);
}
