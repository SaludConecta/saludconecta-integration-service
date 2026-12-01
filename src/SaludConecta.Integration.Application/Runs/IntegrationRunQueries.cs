using SaludConecta.Integration.Application.Abstractions;
using SaludConecta.Integration.Application.Errors;
using SaludConecta.Integration.Application.Ports;
using SaludConecta.Integration.Domain.Runs;

namespace SaludConecta.Integration.Application.Runs;

public sealed record GetIntegrationRunQuery(Guid RunId);

public sealed class GetIntegrationRunQueryHandler(IIntegrationRunRepository runs) : IQueryHandler<GetIntegrationRunQuery, IntegrationRunView>
{
    public async Task<IntegrationRunView> HandleAsync(GetIntegrationRunQuery query, CancellationToken cancellationToken)
    {
        var run = await runs.FindAsync(query.RunId, cancellationToken)
            ?? throw new ResourceNotFoundException("La actualización no existe.");
        return IntegrationRunView.From(run);
    }
}

public sealed record GetIntegrationRunSourcesQuery(Guid RunId);

public sealed class GetIntegrationRunSourcesQueryHandler(IIntegrationRunRepository runs)
    : IQueryHandler<GetIntegrationRunSourcesQuery, IReadOnlyList<SourceResultView>>
{
    public async Task<IReadOnlyList<SourceResultView>> HandleAsync(GetIntegrationRunSourcesQuery query, CancellationToken cancellationToken)
    {
        var run = await runs.FindAsync(query.RunId, cancellationToken)
            ?? throw new ResourceNotFoundException("La actualización no existe.");
        return run.SourceResults.OrderBy(result => result.SourceId, StringComparer.Ordinal).Select(SourceResultView.From).ToList();
    }
}

public sealed record GetPatientIntegrationStatusQuery(Guid PatientId);

/// <summary>Coverage status of each source; UPDATING while a run is in progress.</summary>
public enum SourceCoverageStatus
{
    Responded,
    Unavailable,
    Error,
    Updating
}

public sealed record SourceCoverageView(string SourceId, string Name, SourceCoverageStatus Status, DateTimeOffset? LastUpdatedAt);

public sealed record IntegrationStatusView(Guid PatientId, Guid? LastRunId, CoverageStatus Coverage, DateTimeOffset? LastUpdatedAt, IReadOnlyList<SourceCoverageView> Sources);

/// <summary>Latest coverage of a patient (US014): the last finished run, with each source's state.</summary>
public sealed class GetPatientIntegrationStatusQueryHandler(IIntegrationRunRepository runs, IClinicalSourceCatalog catalog)
    : IQueryHandler<GetPatientIntegrationStatusQuery, IntegrationStatusView>
{
    public async Task<IntegrationStatusView> HandleAsync(GetPatientIntegrationStatusQuery query, CancellationToken cancellationToken)
    {
        var latest = await runs.FindLatestAsync(query.PatientId, cancellationToken);
        if (latest is null)
        {
            return new IntegrationStatusView(query.PatientId, null, CoverageStatus.None, null, []);
        }

        var finished = latest.Status == IntegrationRunStatus.Running
            ? await runs.FindLatestFinishedAsync(query.PatientId, cancellationToken)
            : latest;
        var lastResponded = await runs.GetLastRespondedAtBySourceAsync(query.PatientId, cancellationToken);

        var sources = catalog.Sources.Select(source =>
        {
            var result = finished?.SourceResults.FirstOrDefault(candidate => candidate.SourceId == source.Id);
            var status = latest.Status == IntegrationRunStatus.Running
                ? SourceCoverageStatus.Updating
                : result?.Status switch
                {
                    SourceStatus.Responded => SourceCoverageStatus.Responded,
                    SourceStatus.Error => SourceCoverageStatus.Error,
                    _ => SourceCoverageStatus.Unavailable
                };
            DateTimeOffset? lastUpdatedAt = lastResponded.TryGetValue(source.Id, out var respondedAt) ? respondedAt : null;
            return new SourceCoverageView(source.Id, source.Name, status, lastUpdatedAt);
        }).ToList();

        return new IntegrationStatusView(
            query.PatientId,
            latest.Id,
            finished?.Coverage ?? CoverageStatus.None,
            finished?.FinishedAt,
            sources);
    }
}
