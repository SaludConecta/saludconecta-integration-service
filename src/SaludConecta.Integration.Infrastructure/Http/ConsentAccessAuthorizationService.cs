using System.Net;
using System.Net.Http.Json;
using SaludConecta.Integration.Application.Errors;
using SaludConecta.Integration.Application.Ports;

namespace SaludConecta.Integration.Infrastructure.Http;

/// <summary>C&amp;T <c>POST /internal/v1/authorizations/check</c> and <c>POST /internal/v1/access-records</c>.</summary>
public sealed class ConsentAccessAuthorizationService(IHttpClientFactory httpClientFactory) : IAccessAuthorizationService
{
    public const string HttpClientName = "consent";

    public async Task<AuthorizationDecision> CheckAsync(AuthorizationCheck check, CancellationToken cancellationToken)
    {
        using var response = await SendAsync("internal/v1/authorizations/check",
            new { actorId = check.ActorId, role = check.Role, patientId = check.PatientId, category = check.Category }, cancellationToken);
        if (response.StatusCode != HttpStatusCode.OK)
        {
            throw new DependencyUnavailableException("consent-service", $"Authorization check answered {(int)response.StatusCode}.");
        }

        var body = await response.Content.ReadFromJsonAsync<AuthorizationCheckResponse>(cancellationToken)
            ?? throw new DependencyUnavailableException("consent-service", "Authorization check returned an empty body.");
        return new AuthorizationDecision(body.Decision == "GRANTED", body.LegalBasis, body.ConsentId, body.EmergencyAccessId, body.DenialReason);
    }

    public async Task<Guid> RecordAccessAsync(AccessRecord record, CancellationToken cancellationToken)
    {
        using var response = await SendAsync("internal/v1/access-records", new
        {
            actorId = record.ActorId,
            role = record.Role,
            patientId = record.PatientId,
            category = record.Category,
            resourceDescription = record.ResourceDescription,
            resourceIds = record.ResourceIds,
            legalBasis = record.LegalBasis,
            consentId = record.ConsentId,
            emergencyAccessId = record.EmergencyAccessId
        }, cancellationToken);
        if (response.StatusCode != HttpStatusCode.Created)
        {
            throw new DependencyUnavailableException("consent-service", $"Access record was not confirmed ({(int)response.StatusCode}).");
        }

        var body = await response.Content.ReadFromJsonAsync<RecordAccessResponse>(cancellationToken);
        return body?.RecordId ?? throw new DependencyUnavailableException("consent-service", "Access record returned no id.");
    }

    private async Task<HttpResponseMessage> SendAsync(string path, object body, CancellationToken cancellationToken)
    {
        try
        {
            return await httpClientFactory.CreateClient(HttpClientName).PostAsJsonAsync(path, body, cancellationToken);
        }
        catch (DependencyUnavailableException)
        {
            throw;
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            throw new DependencyUnavailableException("consent-service", "Consent & Traceability did not respond.", exception);
        }
    }

    private sealed record AuthorizationCheckResponse(string Decision, string? LegalBasis, Guid? ConsentId, Guid? EmergencyAccessId, string? DenialReason);

    private sealed record RecordAccessResponse(Guid RecordId);
}
