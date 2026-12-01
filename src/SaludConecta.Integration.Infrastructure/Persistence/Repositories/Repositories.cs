using Microsoft.EntityFrameworkCore;
using SaludConecta.Integration.Domain.Documents;
using SaludConecta.Integration.Domain.Resources;
using SaludConecta.Integration.Domain.Runs;
using SaludConecta.Integration.Domain.Sync;

namespace SaludConecta.Integration.Infrastructure.Persistence.Repositories;

public sealed class IntegrationRunRepository(IntegrationDbContext context) : IIntegrationRunRepository
{
    public async Task AddAsync(IntegrationRun run, CancellationToken cancellationToken) =>
        await context.IntegrationRuns.AddAsync(run, cancellationToken);

    public Task<IntegrationRun?> FindAsync(Guid runId, CancellationToken cancellationToken) =>
        context.IntegrationRuns.FirstOrDefaultAsync(run => run.Id == runId, cancellationToken);

    public Task<bool> HasRunningRunAsync(Guid patientId, CancellationToken cancellationToken) =>
        context.IntegrationRuns.AnyAsync(run => run.PatientId == patientId && run.Status == IntegrationRunStatus.Running, cancellationToken);

    public Task<IntegrationRun?> FindLatestAsync(Guid patientId, CancellationToken cancellationToken) =>
        context.IntegrationRuns
            .Where(run => run.PatientId == patientId)
            .OrderByDescending(run => run.StartedAt)
            .FirstOrDefaultAsync(cancellationToken);

    public Task<IntegrationRun?> FindLatestFinishedAsync(Guid patientId, CancellationToken cancellationToken) =>
        context.IntegrationRuns
            .Where(run => run.PatientId == patientId && run.Status != IntegrationRunStatus.Running)
            .OrderByDescending(run => run.FinishedAt)
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyList<Guid>> ListRunningRunIdsAsync(CancellationToken cancellationToken) =>
        await context.IntegrationRuns
            .Where(run => run.Status == IntegrationRunStatus.Running)
            .OrderBy(run => run.StartedAt)
            .Select(run => run.Id)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyDictionary<string, DateTimeOffset>> GetLastRespondedAtBySourceAsync(Guid patientId, CancellationToken cancellationToken)
    {
        var rows = await context.SourceResults
            .Where(result => result.Status == SourceStatus.Responded &&
                             context.IntegrationRuns.Any(run => run.Id == result.RunId && run.PatientId == patientId))
            .GroupBy(result => result.SourceId)
            .Select(group => new { SourceId = group.Key, LastRespondedAt = group.Max(result => result.FinishedAt) })
            .ToListAsync(cancellationToken);
        return rows.ToDictionary(row => row.SourceId, row => row.LastRespondedAt, StringComparer.Ordinal);
    }
}

public sealed class IntegratedResourceRepository(IntegrationDbContext context) : IIntegratedResourceRepository
{
    public async Task AddAsync(IntegratedResource resource, CancellationToken cancellationToken) =>
        await context.IntegratedResources.AddAsync(resource, cancellationToken);

    public Task<IntegratedResource?> FindAsync(Guid resourceId, CancellationToken cancellationToken) =>
        context.IntegratedResources.FirstOrDefaultAsync(resource => resource.Id == resourceId, cancellationToken);

    public Task<IntegratedResource?> FindByKeyAsync(SourceResourceKey key, CancellationToken cancellationToken) =>
        context.IntegratedResources.FirstOrDefaultAsync(resource =>
            resource.SourceKey.SourceId == key.SourceId &&
            resource.SourceKey.FhirId == key.FhirId &&
            resource.SourceKey.VersionId == key.VersionId, cancellationToken);

    public Task<IntegratedResource?> FindCurrentAsync(string sourceId, string fhirId, CancellationToken cancellationToken) =>
        context.IntegratedResources
            .Where(resource => resource.SourceKey.SourceId == sourceId && resource.SourceKey.FhirId == fhirId &&
                               resource.Status != ResourceIntegrationStatus.Superseded)
            .OrderByDescending(resource => resource.IntegratedAt)
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyList<IntegratedResource>> ListCurrentByPatientAsync(
        Guid patientId,
        ClinicalResourceType? resourceType,
        DateTimeOffset? integratedSince,
        CancellationToken cancellationToken)
    {
        var query = context.IntegratedResources.Where(resource => resource.PatientId == patientId && resource.Status == ResourceIntegrationStatus.Current);
        if (resourceType is { } type)
        {
            query = query.Where(resource => resource.ResourceType == type);
        }

        if (integratedSince is { } since)
        {
            query = query.Where(resource => resource.IntegratedAt >= since);
        }

        return await query.OrderBy(resource => resource.ResourceType).ThenBy(resource => resource.IntegratedAt).ToListAsync(cancellationToken);
    }
}

public sealed class DocumentContentRepository(IntegrationDbContext context) : IDocumentContentRepository
{
    public async Task AddAsync(DocumentContent document, CancellationToken cancellationToken) =>
        await context.DocumentContents.AddAsync(document, cancellationToken);

    public Task<DocumentContent?> FindByDocumentIdAsync(Guid documentId, CancellationToken cancellationToken) =>
        context.DocumentContents.FirstOrDefaultAsync(document => document.DocumentId == documentId, cancellationToken);

    public async Task<IReadOnlyList<DocumentContent>> ListCurrentByDocumentKeyAsync(Guid patientId, string documentKey, CancellationToken cancellationToken) =>
        await Current(patientId).Where(document => document.DocumentKey == documentKey).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<DocumentContent>> ListCurrentRelatingToAsync(Guid patientId, string documentKey, CancellationToken cancellationToken) =>
        await Current(patientId).Where(document => document.RelatesToDocumentKey == documentKey).ToListAsync(cancellationToken);

    private IQueryable<DocumentContent> Current(Guid patientId) =>
        context.DocumentContents.Where(document => document.PatientId == patientId &&
            context.IntegratedResources.Any(resource => resource.Id == document.DocumentId && resource.Status == ResourceIntegrationStatus.Current));
}

public sealed class SyncSubscriptionRepository(IntegrationDbContext context) : ISyncSubscriptionRepository
{
    public Task<SyncSubscription?> FindAsync(Guid patientId, CancellationToken cancellationToken) =>
        context.SyncSubscriptions.FirstOrDefaultAsync(subscription => subscription.PatientId == patientId, cancellationToken);

    public async Task AddAsync(SyncSubscription subscription, CancellationToken cancellationToken) =>
        await context.SyncSubscriptions.AddAsync(subscription, cancellationToken);

    public async Task<IReadOnlyList<Guid>> ListActivePatientIdsAsync(DateTimeOffset now, CancellationToken cancellationToken) =>
        await context.SyncSubscriptions
            .Where(subscription => subscription.ValidUntil > now)
            .Select(subscription => subscription.PatientId)
            .ToListAsync(cancellationToken);
}
