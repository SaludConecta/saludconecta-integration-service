using Microsoft.Extensions.Logging.Abstractions;
using SaludConecta.Integration.Application.Documents;
using SaludConecta.Integration.Application.Resources;
using SaludConecta.Integration.Application.Runs;
using SaludConecta.Integration.Domain.Runs;

namespace SaludConecta.Integration.UnitTests.Fakes;

/// <summary>Application services wired with in-memory fakes (no database or real services).</summary>
public sealed class ApplicationHarness
{
    public ApplicationHarness()
    {
        Runs = new InMemoryRunRepository(Store);
        Resources = new InMemoryResourceRepository(Store);
        Documents = new InMemoryDocumentRepository(Store);
        Identities.Identities[SeedData.RosaId] = SeedData.Rosa;
        Fetcher = new DocumentContentFetcher(Gateway, Storage, Time, NullLogger<DocumentContentFetcher>.Instance);
        Integrator = new ResourceIntegrator(Resources, Documents, Fetcher, Network, Time, NullLogger<ResourceIntegrator>.Instance);
        Starter = new IntegrationRunStarter(Runs, Network, Time);
    }

    public InMemoryStore Store { get; } = new();
    public InMemoryRunRepository Runs { get; }
    public InMemoryResourceRepository Resources { get; }
    public InMemoryDocumentRepository Documents { get; }
    public FakeFhirSourceGateway Gateway { get; } = new();
    public InMemoryDocumentStorage Storage { get; } = new();
    public StaticSourceCatalog Catalog { get; } = new(SeedData.SourceA, SeedData.SourceB);
    public StaticIdentityProvider Identities { get; } = new();
    public RecordingOutbox Outbox { get; } = new();
    public RecordingQueue Queue { get; } = new();
    public FixedNetwork Network { get; } = new();
    public FixedCorrelation Correlation { get; } = new();
    public ManualTimeProvider Time { get; } = new(new DateTimeOffset(2026, 12, 1, 15, 0, 0, TimeSpan.Zero));
    public DocumentContentFetcher Fetcher { get; }
    public ResourceIntegrator Integrator { get; }
    public IntegrationRunStarter Starter { get; }

    public ExecuteIntegrationRunCommandHandler ExecuteHandler() =>
        new(Runs, Identities, Catalog, Gateway, Integrator, Outbox, Store, Time, NullLogger<ExecuteIntegrationRunCommandHandler>.Instance);

    /// <summary>Creates a RUNNING run for Rosa, executes it and returns it.</summary>
    public async Task<IntegrationRun> RunForRosaAsync(IntegrationTrigger trigger = IntegrationTrigger.ConsentGranted)
    {
        var run = (await Starter.TryStartAsync(SeedData.RosaId, trigger, trigger == IntegrationTrigger.Manual ? Guid.NewGuid() : null, "corr-run", CancellationToken.None))!;
        await Store.SaveChangesAsync(CancellationToken.None);
        await ExecuteHandler().HandleAsync(new ExecuteIntegrationRunCommand(run.Id), CancellationToken.None);
        Time.Advance(TimeSpan.FromMinutes(1));
        return run;
    }

    public void BothSourcesRespondForRosa()
    {
        Gateway.Records["fuente-a"] = SeedData.RecordFor(SeedData.SourceA, "rosa");
        Gateway.Records["fuente-b"] = SeedData.RecordFor(SeedData.SourceB, "rosa");
    }
}
