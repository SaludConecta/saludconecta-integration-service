using System.Net.Http.Json;
using System.Text.Json;
using SaludConecta.Integration.IntegrationTests.Infrastructure;

namespace SaludConecta.Integration.IntegrationTests.Scenarios;

/// <summary>clinical-integration.feature: "Precarga al otorgarse un consentimiento".</summary>
public sealed class PreloadEventsTests(IntegrationServiceFixture fixture) : IntegrationTestBase(fixture)
{
    private static object Envelope(Guid eventId, string eventType, object payload) => new
    {
        eventId,
        eventType,
        version = 1,
        occurredAt = DateTimeOffset.UtcNow,
        correlationId = Guid.NewGuid(),
        producer = "consent-service",
        payload
    };

    [Fact]
    public async Task Should_RunIntegrationWithConsentGrantedTrigger_When_ConsentGrantedEventIsReceived()
    {
        var eventId = Guid.NewGuid();
        var rosa = FakeExternalServices.RosaId;
        var envelope = Envelope(eventId, "ConsentGrantedEvent", new
        {
            consentId = Guid.NewGuid(),
            requestId = Guid.NewGuid(),
            patientId = rosa,
            professionalId = TestTokens.LuisAccountId,
            scope = new[] { "ALLERGIES", "CONDITIONS", "MEDICATIONS", "OBSERVATIONS", "ENCOUNTERS", "DOCUMENTS" },
            validUntil = DateTimeOffset.UtcNow.AddDays(30)
        });

        await Fixture.Events.PublishAsync("consent-granted", envelope);

        var integrated = await Fixture.Events.WaitForAsync("ResourcesIntegratedEvent", payload => payload.GetProperty("patientId").GetGuid() == rosa);
        var runId = integrated.Payload.GetProperty("runId").GetGuid();
        using var client = Professional();
        var run = await client.GetFromJsonAsync<JsonElement>($"/api/v1/integration-runs/{runId}");
        Assert.Equal("CONSENT_GRANTED", run.GetProperty("trigger").GetString());
        Assert.Equal("COMPLETE", run.GetProperty("coverage").GetString());
        Assert.Equal(1L, await Fixture.ScalarAsync<long>("SELECT count(*) FROM inbox_messages WHERE event_id = @id", ("id", eventId)));
        Assert.Equal(1L, await Fixture.ScalarAsync<long>("SELECT count(*) FROM sync_subscriptions WHERE patient_id = @id", ("id", rosa)));

        // Idempotent consumer: the same event again does not start another run.
        await Fixture.Events.PublishAsync("consent-granted", envelope);
        await Task.Delay(TimeSpan.FromSeconds(2));
        Assert.Equal(1L, await Fixture.ScalarAsync<long>("SELECT count(*) FROM integration_runs WHERE patient_id = @id", ("id", rosa)));
    }

    [Fact]
    public async Task Should_PreloadPatientWithoutAccount_When_EmergencyAccessIsGranted()
    {
        var jorge = FakeExternalServices.JorgeId;

        await Fixture.Events.PublishAsync("emergency-access-granted", Envelope(Guid.NewGuid(), "EmergencyAccessGrantedEvent", new
        {
            emergencyAccessId = Guid.NewGuid(),
            patientId = jorge,
            professionalId = TestTokens.LuisAccountId,
            establishmentId = Guid.Parse("11111111-0000-0000-0000-000000000002"),
            endsAt = DateTimeOffset.UtcNow.AddHours(4),
            scope = new[] { "ALLERGIES", "CONDITIONS", "MEDICATIONS", "OBSERVATIONS" }
        }));

        var integrated = await Fixture.Events.WaitForAsync("ResourcesIntegratedEvent", payload => payload.GetProperty("patientId").GetGuid() == jorge);
        Assert.Equal("COMPLETE", integrated.Payload.GetProperty("coverage").GetString());
        Assert.Equal("Emergency", await Fixture.ScalarAsync<string>("SELECT trigger FROM integration_runs WHERE patient_id = @id", ("id", jorge)));
        var allergies = await IntegratedResourcesAsync(jorge, "AllergyIntolerance");
        Assert.Equal("fuente-b", Assert.Single(allergies).GetProperty("sourceKey").GetProperty("sourceId").GetString());
    }
}
