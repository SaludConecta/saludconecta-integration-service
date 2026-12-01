namespace SaludConecta.Integration.Domain.Runs;

/// <summary>Outcome of querying one clinical source during an <see cref="IntegrationRun"/>.</summary>
public sealed class SourceResult
{
    private SourceResult()
    {
        SourceId = string.Empty;
        SourceName = string.Empty;
    }

    private SourceResult(string sourceId, string sourceName, SourceStatus status, int resourceCount, DateTimeOffset finishedAt, string? errorCode)
    {
        Id = Guid.NewGuid();
        SourceId = sourceId;
        SourceName = sourceName;
        Status = status;
        ResourceCount = resourceCount;
        FinishedAt = finishedAt;
        ErrorCode = errorCode;
    }

    public Guid Id { get; private set; }
    public Guid RunId { get; private set; }
    public string SourceId { get; private set; }
    public string SourceName { get; private set; }
    public SourceStatus Status { get; private set; }
    public int ResourceCount { get; private set; }
    public DateTimeOffset FinishedAt { get; private set; }
    public string? ErrorCode { get; private set; }

    public static SourceResult Responded(string sourceId, string sourceName, int resourceCount, DateTimeOffset finishedAt)
    {
        if (resourceCount < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(resourceCount));
        }

        return new SourceResult(sourceId, sourceName, SourceStatus.Responded, resourceCount, finishedAt, null);
    }

    public static SourceResult Unavailable(string sourceId, string sourceName, string errorCode, DateTimeOffset finishedAt) =>
        new(sourceId, sourceName, SourceStatus.Unavailable, 0, finishedAt, errorCode);

    public static SourceResult Error(string sourceId, string sourceName, string errorCode, DateTimeOffset finishedAt) =>
        new(sourceId, sourceName, SourceStatus.Error, 0, finishedAt, errorCode);
}
