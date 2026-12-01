using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace SaludConecta.Integration.IntegrationTests.Infrastructure;

/// <summary>
/// Primary handler of every HttpClient of the service under test: routes to the fake FHIR sources and to
/// fake IAM and Consent &amp; Traceability built from the seed data (seed/users.json).
/// </summary>
public sealed class FakeExternalServices : HttpMessageHandler
{
    public const string IamHost = "iam.test";
    public const string ConsentHost = "consent.test";
    public const string ServiceToken = "service-token-for-tests";

    public static readonly Guid RosaId = Guid.Parse("22222222-0000-0000-0000-000000000001");
    public static readonly Guid PedroId = Guid.Parse("22222222-0000-0000-0000-000000000002");
    public static readonly Guid JorgeId = Guid.Parse("22222222-0000-0000-0000-000000000003");
    public static readonly Guid ConsentId = Guid.Parse("33333333-0000-0000-0000-000000000001");

    private static readonly Dictionary<Guid, object> Users = new()
    {
        // Patients with an account: IAM answers with the account (userId = accountId, not the patientId).
        [RosaId] = new { userId = Guid.NewGuid(), role = "PATIENT", fullName = "Rosa Huamán", patientId = RosaId, documentType = "DNI", documentNumber = "70000001", status = "ACTIVE", hasAccount = true },
        [PedroId] = new { userId = Guid.NewGuid(), role = "PATIENT", fullName = "Pedro Ramos", patientId = PedroId, documentType = "DNI", documentNumber = "70000002", status = "ACTIVE", hasAccount = true },
        [JorgeId] = new { userId = JorgeId, role = "PATIENT", fullName = "Jorge Quispe", patientId = JorgeId, documentType = "DNI", documentNumber = "70000003", hasAccount = false }
    };

    public FakeFhirServer SourceA { get; } = new("fuente-a");
    public FakeFhirServer SourceB { get; } = new("fuente-b");

    public ConcurrentBag<Guid> DeniedPatients { get; } = [];
    public bool AccessRecordsFail { get; set; }
    public ConcurrentQueue<JsonElement> AuthorizationChecks { get; } = new();
    public ConcurrentQueue<JsonElement> AccessRecords { get; } = new();

    public void Reset()
    {
        SourceA.Reset();
        SourceB.Reset();
        DeniedPatients.Clear();
        AccessRecordsFail = false;
        AuthorizationChecks.Clear();
        AccessRecords.Clear();
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var host = request.RequestUri!.Host;
        return host switch
        {
            "fuente-a.test" => SourceA.Handle(request),
            "fuente-b.test" => SourceB.Handle(request),
            IamHost => Iam(request),
            ConsentHost => await ConsentAsync(request, cancellationToken),
            _ => throw new HttpRequestException($"Unknown host {host}.")
        };
    }

    private static HttpResponseMessage Iam(HttpRequestMessage request)
    {
        var path = request.RequestUri!.AbsolutePath;
        if (request.Method == HttpMethod.Post && path == "/internal/v1/service-tokens")
        {
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new { accessToken = ServiceToken, expiresIn = 600, role = "SERVICE" }) };
        }

        if (request.Headers.Authorization?.Parameter != ServiceToken)
        {
            return new HttpResponseMessage(HttpStatusCode.Unauthorized);
        }

        const string usersPrefix = "/internal/v1/users/";
        if (request.Method == HttpMethod.Get && path.StartsWith(usersPrefix, StringComparison.Ordinal) &&
            Guid.TryParse(path[usersPrefix.Length..], out var id) && Users.TryGetValue(id, out var user))
        {
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(user) };
        }

        return new HttpResponseMessage(HttpStatusCode.NotFound);
    }

    private async Task<HttpResponseMessage> ConsentAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (request.Headers.Authorization?.Parameter != ServiceToken)
        {
            return new HttpResponseMessage(HttpStatusCode.Unauthorized);
        }

        var body = await request.Content!.ReadFromJsonAsync<JsonElement>(cancellationToken);
        switch (request.RequestUri!.AbsolutePath)
        {
            case "/internal/v1/authorizations/check":
                AuthorizationChecks.Enqueue(body);
                var patientId = body.GetProperty("patientId").GetGuid();
                object decision = DeniedPatients.Contains(patientId)
                    ? new { decision = "DENIED", legalBasis = (string?)null, consentId = (Guid?)null, emergencyAccessId = (Guid?)null, denialReason = (string?)"NO_ACTIVE_CONSENT" }
                    : new { decision = "GRANTED", legalBasis = (string?)"CONSENT", consentId = (Guid?)ConsentId, emergencyAccessId = (Guid?)null, denialReason = (string?)null };
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(decision) };
            case "/internal/v1/access-records":
                if (AccessRecordsFail)
                {
                    return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
                }

                AccessRecords.Enqueue(body);
                return new HttpResponseMessage(HttpStatusCode.Created) { Content = JsonContent.Create(new { recordId = Guid.NewGuid() }) };
            default:
                return new HttpResponseMessage(HttpStatusCode.NotFound);
        }
    }

    // Shared by every HttpClient handler chain of the factory: it must survive handler rotation.
    protected override void Dispose(bool disposing)
    {
    }
}
