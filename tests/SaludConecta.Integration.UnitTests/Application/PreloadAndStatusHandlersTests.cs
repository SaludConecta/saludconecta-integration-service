using Microsoft.Extensions.Logging.Abstractions;
using SaludConecta.Integration.Application.Preload;
using SaludConecta.Integration.Application.Runs;
using SaludConecta.Integration.Domain.Runs;
using SaludConecta.Integration.UnitTests.Fakes;

namespace SaludConecta.Integration.UnitTests.Application;

public sealed class PreloadAndStatusHandlersTests
{
    private readonly ApplicationHarness _harness = new();

    private PreloadPatientCommandHandler PreloadHandler() =>
        new(new InMemoryInbox(_harness.Store), new InMemorySubscriptionRepository(_harness.Store), _harness.Starter, _harness.Store, _harness.Queue,
            _harness.Network, _harness.Time, NullLogger<PreloadPatientCommandHandler>.Instance);

    private PreloadPatientCommand ConsentGranted(Guid eventId) =>
        new(eventId, "ConsentGrantedEvent", SeedData.RosaId, IntegrationTrigger.ConsentGranted, _harness.Time.GetUtcNow().AddDays(30), "corr-event");

    [Fact]
    public async Task Should_StartConsentGrantedRun_When_ConsentGrantedEventIsReceived()
    {
        var runId = await PreloadHandler().HandleAsync(ConsentGranted(Guid.NewGuid()), CancellationToken.None);

        var run = Assert.Single(_harness.Store.Runs);
        Assert.Equal(run.Id, runId);
        Assert.Equal(IntegrationTrigger.ConsentGranted, run.Trigger);
        Assert.Equal("corr-event", run.CorrelationId);
        Assert.Equal([run.Id], _harness.Queue.Enqueued);
        Assert.Single(_harness.Store.Subscriptions);
    }

    [Fact]
    public async Task Should_IgnoreEvent_When_ItWasAlreadyProcessed()
    {
        var eventId = Guid.NewGuid();
        await PreloadHandler().HandleAsync(ConsentGranted(eventId), CancellationToken.None);

        var second = await PreloadHandler().HandleAsync(ConsentGranted(eventId), CancellationToken.None);

        Assert.Null(second);
        Assert.Single(_harness.Store.Runs);
    }

    [Fact]
    public async Task Should_StartEmergencyRun_When_EmergencyAccessIsGranted()
    {
        var command = new PreloadPatientCommand(Guid.NewGuid(), "EmergencyAccessGrantedEvent", SeedData.RosaId, IntegrationTrigger.Emergency,
            _harness.Time.GetUtcNow().AddHours(4), "corr");

        await PreloadHandler().HandleAsync(command, CancellationToken.None);

        Assert.Equal(IntegrationTrigger.Emergency, Assert.Single(_harness.Store.Runs).Trigger);
    }

    [Fact]
    public async Task Should_SynchronizeOnlyPatientsWithAccessInForce_When_ScheduledSyncRuns()
    {
        await PreloadHandler().HandleAsync(ConsentGranted(Guid.NewGuid()), CancellationToken.None);
        _harness.BothSourcesRespondForRosa();
        await _harness.ExecuteHandler().HandleAsync(new ExecuteIntegrationRunCommand(_harness.Store.Runs[0].Id), CancellationToken.None);
        var scheduled = new RunScheduledSyncCommandHandler(new InMemorySubscriptionRepository(_harness.Store), _harness.Starter, _harness.Store, _harness.Queue,
            _harness.Time, NullLogger<RunScheduledSyncCommandHandler>.Instance);

        Assert.Equal(1, await scheduled.HandleAsync(new RunScheduledSyncCommand(), CancellationToken.None));
        Assert.Contains(_harness.Store.Runs, run => run.Trigger == IntegrationTrigger.Scheduled);

        _harness.Time.Advance(TimeSpan.FromDays(31));
        Assert.Equal(0, await scheduled.HandleAsync(new RunScheduledSyncCommand(), CancellationToken.None));
    }

    [Fact]
    public async Task Should_ReportPartialCoverageAndUnavailableSource_When_LastRunWasPartial()
    {
        _harness.Gateway.Records["fuente-a"] = SeedData.RecordFor(SeedData.SourceA, "rosa");
        var run = await _harness.RunForRosaAsync();
        var handler = new GetPatientIntegrationStatusQueryHandler(_harness.Runs, _harness.Catalog);

        var status = await handler.HandleAsync(new GetPatientIntegrationStatusQuery(SeedData.RosaId), CancellationToken.None);

        Assert.Equal(run.Id, status.LastRunId);
        Assert.Equal(CoverageStatus.Partial, status.Coverage);
        Assert.Equal(SourceCoverageStatus.Responded, status.Sources.Single(source => source.SourceId == "fuente-a").Status);
        var sourceB = status.Sources.Single(source => source.SourceId == "fuente-b");
        Assert.Equal(SourceCoverageStatus.Unavailable, sourceB.Status);
        Assert.Null(sourceB.LastUpdatedAt);
    }

    [Fact]
    public async Task Should_ReportNoCoverage_When_PatientWasNeverIntegrated()
    {
        var handler = new GetPatientIntegrationStatusQueryHandler(_harness.Runs, _harness.Catalog);

        var status = await handler.HandleAsync(new GetPatientIntegrationStatusQuery(Guid.NewGuid()), CancellationToken.None);

        Assert.Null(status.LastRunId);
        Assert.Equal(CoverageStatus.None, status.Coverage);
        Assert.Empty(status.Sources);
    }
}
