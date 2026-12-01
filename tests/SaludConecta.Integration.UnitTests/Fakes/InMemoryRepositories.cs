using SaludConecta.Integration.Application.Abstractions;
using SaludConecta.Integration.Application.Ports;
using SaludConecta.Integration.Domain.Documents;
using SaludConecta.Integration.Domain.Resources;
using SaludConecta.Integration.Domain.Runs;
using SaludConecta.Integration.Domain.Shared;
using SaludConecta.Integration.Domain.Sync;

namespace SaludConecta.Integration.UnitTests.Fakes;

/// <summary>In-memory store shared by the fake repositories. "Saved" state is what queries see, like a database.</summary>
public sealed class InMemoryStore : IUnitOfWork
{
    public List<IntegrationRun> Runs { get; } = [];
    public List<IntegratedResource> Resources { get; } = [];
    public List<DocumentContent> Documents { get; } = [];
    public List<SyncSubscription> Subscriptions { get; } = [];
    public HashSet<Guid> Inbox { get; } = [];

    public List<IntegrationRun> PendingRuns { get; } = [];
    public List<IntegratedResource> PendingResources { get; } = [];
    public List<DocumentContent> PendingDocuments { get; } = [];
    public List<SyncSubscription> PendingSubscriptions { get; } = [];
    public HashSet<Guid> PendingInbox { get; } = [];

    public int SaveCount { get; private set; }

    public Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        Runs.AddRange(PendingRuns);
        Resources.AddRange(PendingResources);
        Documents.AddRange(PendingDocuments);
        Subscriptions.AddRange(PendingSubscriptions);
        Inbox.UnionWith(PendingInbox);
        PendingRuns.Clear();
        PendingResources.Clear();
        PendingDocuments.Clear();
        PendingSubscriptions.Clear();
        PendingInbox.Clear();
        SaveCount++;
        return Task.CompletedTask;
    }
}

public sealed class InMemoryRunRepository(InMemoryStore store) : IIntegrationRunRepository
{
    public Task AddAsync(IntegrationRun run, CancellationToken cancellationToken)
    {
        store.PendingRuns.Add(run);
        return Task.CompletedTask;
    }

    public Task<IntegrationRun?> FindAsync(Guid runId, CancellationToken cancellationToken) =>
        Task.FromResult(store.Runs.FirstOrDefault(run => run.Id == runId));

    public Task<bool> HasRunningRunAsync(Guid patientId, CancellationToken cancellationToken) =>
        Task.FromResult(store.Runs.Any(run => run.PatientId == patientId && run.Status == IntegrationRunStatus.Running));

    public Task<IntegrationRun?> FindLatestAsync(Guid patientId, CancellationToken cancellationToken) =>
        Task.FromResult(store.Runs.Where(run => run.PatientId == patientId).MaxBy(run => run.StartedAt));

    public Task<IntegrationRun?> FindLatestFinishedAsync(Guid patientId, CancellationToken cancellationToken) =>
        Task.FromResult(store.Runs.Where(run => run.PatientId == patientId && run.Status != IntegrationRunStatus.Running).MaxBy(run => run.FinishedAt));

    public Task<IReadOnlyList<Guid>> ListRunningRunIdsAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<Guid>>(store.Runs.Where(run => run.Status == IntegrationRunStatus.Running).Select(run => run.Id).ToList());

    public Task<IReadOnlyDictionary<string, DateTimeOffset>> GetLastRespondedAtBySourceAsync(Guid patientId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyDictionary<string, DateTimeOffset>>(store.Runs
            .Where(run => run.PatientId == patientId)
            .SelectMany(run => run.SourceResults)
            .Where(result => result.Status == SourceStatus.Responded)
            .GroupBy(result => result.SourceId)
            .ToDictionary(group => group.Key, group => group.Max(result => result.FinishedAt)));
}

public sealed class InMemoryResourceRepository(InMemoryStore store) : IIntegratedResourceRepository
{
    public Task AddAsync(IntegratedResource resource, CancellationToken cancellationToken)
    {
        store.PendingResources.Add(resource);
        return Task.CompletedTask;
    }

    public Task<IntegratedResource?> FindAsync(Guid resourceId, CancellationToken cancellationToken) =>
        Task.FromResult(store.Resources.FirstOrDefault(resource => resource.Id == resourceId));

    public Task<IntegratedResource?> FindByKeyAsync(SourceResourceKey key, CancellationToken cancellationToken) =>
        Task.FromResult(store.Resources.FirstOrDefault(resource => resource.SourceKey == key));

    public Task<IntegratedResource?> FindCurrentAsync(string sourceId, string fhirId, CancellationToken cancellationToken) =>
        Task.FromResult(store.Resources
            .Where(resource => resource.SourceKey.SourceId == sourceId && resource.SourceKey.FhirId == fhirId && resource.Status != ResourceIntegrationStatus.Superseded)
            .MaxBy(resource => resource.IntegratedAt));

    public Task<IReadOnlyList<IntegratedResource>> ListCurrentByPatientAsync(Guid patientId, ClinicalResourceType? resourceType, DateTimeOffset? integratedSince, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<IntegratedResource>>(store.Resources
            .Where(resource => resource.PatientId == patientId && resource.Status == ResourceIntegrationStatus.Current)
            .Where(resource => resourceType is null || resource.ResourceType == resourceType)
            .Where(resource => integratedSince is null || resource.IntegratedAt >= integratedSince)
            .ToList());
}

public sealed class InMemoryDocumentRepository(InMemoryStore store) : IDocumentContentRepository
{
    public Task AddAsync(DocumentContent document, CancellationToken cancellationToken)
    {
        store.PendingDocuments.Add(document);
        return Task.CompletedTask;
    }

    public Task<DocumentContent?> FindByDocumentIdAsync(Guid documentId, CancellationToken cancellationToken) =>
        Task.FromResult(store.Documents.FirstOrDefault(document => document.DocumentId == documentId));

    public Task<IReadOnlyList<DocumentContent>> ListCurrentByDocumentKeyAsync(Guid patientId, string documentKey, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<DocumentContent>>(Current(patientId).Where(document => document.DocumentKey == documentKey).ToList());

    public Task<IReadOnlyList<DocumentContent>> ListCurrentRelatingToAsync(Guid patientId, string documentKey, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<DocumentContent>>(Current(patientId).Where(document => document.RelatesToDocumentKey == documentKey).ToList());

    private IEnumerable<DocumentContent> Current(Guid patientId) =>
        store.Documents.Where(document => document.PatientId == patientId &&
            store.Resources.Any(resource => resource.Id == document.DocumentId && resource.Status == ResourceIntegrationStatus.Current));
}

public sealed class InMemorySubscriptionRepository(InMemoryStore store) : ISyncSubscriptionRepository
{
    public Task<SyncSubscription?> FindAsync(Guid patientId, CancellationToken cancellationToken) =>
        Task.FromResult(store.Subscriptions.FirstOrDefault(subscription => subscription.PatientId == patientId));

    public Task AddAsync(SyncSubscription subscription, CancellationToken cancellationToken)
    {
        store.PendingSubscriptions.Add(subscription);
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<Guid>> ListActivePatientIdsAsync(DateTimeOffset now, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<Guid>>(store.Subscriptions.Where(subscription => subscription.IsActive(now)).Select(subscription => subscription.PatientId).ToList());
}

public sealed class InMemoryInbox(InMemoryStore store) : IInbox
{
    public Task<bool> TryRegisterAsync(Guid eventId, string eventType, CancellationToken cancellationToken) =>
        Task.FromResult(!store.Inbox.Contains(eventId) && store.PendingInbox.Add(eventId));
}

public sealed record RecordedEvent(string EventType, object Payload, string CorrelationId);

public sealed class RecordingOutbox : IOutbox
{
    public List<RecordedEvent> Events { get; } = [];

    public void Add<TPayload>(string eventType, TPayload payload, string correlationId) where TPayload : class =>
        Events.Add(new RecordedEvent(eventType, payload, correlationId));

    public IEnumerable<TPayload> OfType<TPayload>() => Events.Select(recorded => recorded.Payload).OfType<TPayload>();
}

public sealed class RecordingQueue : IIntegrationRunQueue, IIntegrityRepairQueue
{
    public List<Guid> Enqueued { get; } = [];

    void IIntegrationRunQueue.Enqueue(Guid runId) => Enqueued.Add(runId);

    void IIntegrityRepairQueue.Enqueue(Guid resourceId) => Enqueued.Add(resourceId);
}

public sealed class FixedCorrelation(string correlationId = "corr-test") : ICorrelationContext
{
    public string CorrelationId { get; } = correlationId;
}

public sealed class FixedNetwork : INetworkContext
{
    public string NetworkId => "ris-test";
}

public sealed class ManualTimeProvider(DateTimeOffset start) : TimeProvider
{
    private DateTimeOffset _now = start;

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan delta) => _now += delta;
}
