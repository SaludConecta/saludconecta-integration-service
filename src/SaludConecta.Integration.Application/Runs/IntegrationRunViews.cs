using SaludConecta.Integration.Domain.Runs;

namespace SaludConecta.Integration.Application.Runs;

public sealed record IntegrationRunView(
    Guid RunId,
    Guid PatientId,
    IntegrationTrigger Trigger,
    IntegrationRunStatus Status,
    CoverageStatus Coverage,
    DateTimeOffset StartedAt,
    DateTimeOffset? FinishedAt)
{
    public static IntegrationRunView From(IntegrationRun run) =>
        new(run.Id, run.PatientId, run.Trigger, run.Status, run.Coverage, run.StartedAt, run.FinishedAt);
}

public sealed record SourceResultView(
    string SourceId,
    string Name,
    SourceStatus Status,
    int ResourceCount,
    DateTimeOffset? FinishedAt,
    string? ErrorCode)
{
    public static SourceResultView From(SourceResult result) =>
        new(result.SourceId, result.SourceName, result.Status, result.ResourceCount, result.FinishedAt, result.ErrorCode);
}
