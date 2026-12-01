using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using SaludConecta.Integration.IntegrationTests.Infrastructure;

namespace SaludConecta.Integration.IntegrationTests.Scenarios;

/// <summary>clinical-integration.feature: @US013 @TS005 "Actualización completa", @US013 @US014 "Una fuente no responde".</summary>
public sealed class IntegrationRunsEndpointTests(IntegrationServiceFixture fixture) : IntegrationTestBase(fixture)
{
    private static readonly Guid Rosa = FakeExternalServices.RosaId;

    [Fact]
    public async Task Should_QueryBothSourcesWithCompleteCoverageAndPublishEvent_When_ProfessionalWithConsentRequestsUpdate()
    {
        var run = await RunAndWaitAsync(Rosa);

        Assert.Equal("COMPLETED", run.GetProperty("status").GetString());
        Assert.Equal("COMPLETE", run.GetProperty("coverage").GetString());
        Assert.Equal("MANUAL", run.GetProperty("trigger").GetString());
        var runId = run.GetProperty("runId").GetGuid();

        using var client = Professional();
        var sources = await client.GetFromJsonAsync<List<JsonElement>>($"/api/v1/integration-runs/{runId}/sources");
        Assert.Equal(["fuente-a", "fuente-b"], sources!.Select(source => source.GetProperty("sourceId").GetString()));
        Assert.All(sources!, source =>
        {
            Assert.Equal("RESPONDED", source.GetProperty("status").GetString());
            Assert.True(source.GetProperty("resourceCount").GetInt32() > 0);
        });

        var integrated = await Fixture.Events.WaitForAsync("ResourcesIntegratedEvent", payload => payload.GetProperty("runId").GetGuid() == runId);
        Assert.Equal("resources-integrated", integrated.RoutingKey);
        Assert.Equal("integration-service", integrated.Envelope.GetProperty("producer").GetString());
        Assert.Equal(1, integrated.Envelope.GetProperty("version").GetInt32());
        Assert.Equal("COMPLETE", integrated.Payload.GetProperty("coverage").GetString());
        Assert.True(integrated.Payload.GetProperty("changes").GetArrayLength() > 0);

        // Authorization and audit were confirmed with C&T before integrating (rule 1).
        var check = Assert.Single(External.AuthorizationChecks);
        Assert.Equal("ALLERGIES", check.GetProperty("category").GetString());
        Assert.Equal(TestTokens.LuisAccountId, check.GetProperty("actorId").GetGuid());
        var record = Assert.Single(External.AccessRecords);
        Assert.Equal("CONSENT", record.GetProperty("legalBasis").GetString());
        Assert.Equal(FakeExternalServices.ConsentId, record.GetProperty("consentId").GetGuid());
    }

    [Fact]
    public async Task Should_KeepSourceAAndReportPartialCoverage_When_SourceBIsDown()
    {
        External.SourceB.IsDown = true;

        var run = await RunAndWaitAsync(Rosa);

        Assert.Equal("COMPLETED", run.GetProperty("status").GetString());
        Assert.Equal("PARTIAL", run.GetProperty("coverage").GetString());
        var runId = run.GetProperty("runId").GetGuid();
        using var client = Professional();
        var sources = await client.GetFromJsonAsync<List<JsonElement>>($"/api/v1/integration-runs/{runId}/sources");
        var sourceB = sources!.Single(source => source.GetProperty("sourceId").GetString() == "fuente-b");
        Assert.Equal("UNAVAILABLE", sourceB.GetProperty("status").GetString());
        Assert.Equal("Hospital Regional", sourceB.GetProperty("name").GetString());
        Assert.False(string.IsNullOrEmpty(sourceB.GetProperty("errorCode").GetString()));

        var status = await client.GetFromJsonAsync<JsonElement>($"/api/v1/patients/{Rosa}/integration-status");
        Assert.Equal(runId, status.GetProperty("lastRunId").GetGuid());
        Assert.Equal("PARTIAL", status.GetProperty("coverage").GetProperty("status").GetString());
        var coverageB = status.GetProperty("coverage").GetProperty("sources").EnumerateArray().Single(source => source.GetProperty("sourceId").GetString() == "fuente-b");
        Assert.Equal("UNAVAILABLE", coverageB.GetProperty("status").GetString());

        var unavailable = await Fixture.Events.WaitForAsync("SourceUnavailableEvent", payload => payload.GetProperty("runId").GetGuid() == runId);
        Assert.Equal("fuente-b", unavailable.Payload.GetProperty("sourceId").GetString());
        await Fixture.Events.WaitForAsync("ResourcesIntegratedEvent", payload => payload.GetProperty("coverage").GetString() == "PARTIAL");

        var resources = await IntegratedResourcesAsync(Rosa);
        Assert.NotEmpty(resources);
        Assert.All(resources, resource => Assert.Equal("fuente-a", resource.GetProperty("sourceKey").GetProperty("sourceId").GetString()));
    }

    [Fact]
    public async Task Should_Return403WithoutRunOrAudit_When_ConsentServiceDeniesAccess()
    {
        External.DeniedPatients.Add(Rosa);
        using var client = Professional();

        var response = await client.PostAsJsonAsync("/api/v1/integration-runs", new { patientId = Rosa });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(403, problem.GetProperty("status").GetInt32());
        Assert.False(string.IsNullOrEmpty(problem.GetProperty("correlationId").GetString()));
        Assert.Empty(External.AccessRecords);
        Assert.Equal(0L, await Fixture.ScalarAsync<long>("SELECT count(*) FROM integration_runs"));
    }

    [Fact]
    public async Task Should_RejectAndNotIntegrate_When_AccessAuditFails()
    {
        External.AccessRecordsFail = true;
        using var client = Professional();

        var response = await client.PostAsJsonAsync("/api/v1/integration-runs", new { patientId = Rosa });

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal(0L, await Fixture.ScalarAsync<long>("SELECT count(*) FROM integration_runs"));
        Assert.DoesNotContain(External.SourceA.Requests, request => request.Contains("Patient", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Should_Return409_When_PatientAlreadyHasRunningRun()
    {
        await Fixture.ExecuteAsync(
            "INSERT INTO integration_runs (id, network_id, patient_id, trigger, status, coverage, correlation_id, started_at) " +
            "VALUES (@id, 'ris-lima-norte-demo', @patient, 'ConsentGranted', 'Running', 'None', 'corr', now())",
            ("id", Guid.NewGuid()), ("patient", Rosa));
        using var client = Professional();

        var response = await client.PostAsJsonAsync("/api/v1/integration-runs", new { patientId = Rosa });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task Should_Return400_When_PatientIdIsMissing()
    {
        using var client = Professional();

        var response = await client.PostAsJsonAsync("/api/v1/integration-runs", new { });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(problem.TryGetProperty("errors", out _));
    }

    [Fact]
    public async Task Should_Return401_When_RequestHasNoToken()
    {
        using var client = Fixture.CreateClient();

        var response = await client.PostAsJsonAsync("/api/v1/integration-runs", new { patientId = Rosa });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Should_Return401_When_TokenIsSignedByAnotherKey()
    {
        var foreignKey = new Microsoft.IdentityModel.Tokens.RsaSecurityKey(System.Security.Cryptography.RSA.Create(2048));
        using var client = Fixture.CreateClient(Fixture.Tokens.Create("PROFESSIONAL", Guid.NewGuid(), [], key: foreignKey));

        var response = await client.GetAsync($"/api/v1/patients/{Rosa}/integration-status");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData("PATIENT")]
    [InlineData("ADMIN")]
    [InlineData("SERVICE")]
    public async Task Should_Return403_When_RoleIsNotProfessional(string role)
    {
        using var client = Fixture.CreateClient(Fixture.Tokens.Create(role, Guid.NewGuid(), []));

        var response = await client.PostAsJsonAsync("/api/v1/integration-runs", new { patientId = Rosa });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Should_Return404_When_RunDoesNotExist()
    {
        using var client = Professional();

        var response = await client.GetAsync($"/api/v1/integration-runs/{Guid.NewGuid()}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Should_PropagateCorrelationId_When_ClientSendsIt()
    {
        using var client = Professional();
        client.DefaultRequestHeaders.Add("X-Correlation-Id", "it-correlation-0001");

        var response = await client.GetAsync($"/api/v1/integration-runs/{Guid.NewGuid()}");
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal("it-correlation-0001", response.Headers.GetValues("X-Correlation-Id").Single());
        Assert.Equal("it-correlation-0001", problem.GetProperty("correlationId").GetString());
    }

    [Fact]
    public async Task Should_ExposeHealthAndSwagger_When_ServiceIsUp()
    {
        using var client = Fixture.CreateClient();

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/openapi/v1.json")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/swagger/index.html")).StatusCode);
    }
}
