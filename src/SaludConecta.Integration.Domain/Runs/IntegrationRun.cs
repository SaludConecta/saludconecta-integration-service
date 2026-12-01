using SaludConecta.Integration.Domain.Shared;

namespace SaludConecta.Integration.Domain.Runs;

/// <summary>
/// One execution of the integration of a patient's information from every configured clinical source.
/// </summary>
public sealed class IntegrationRun
{
    private readonly List<SourceResult> _sourceResults = [];

    private IntegrationRun()
    {
        NetworkId = string.Empty;
        CorrelationId = string.Empty;
    }

    private IntegrationRun(string networkId, Guid patientId, IntegrationTrigger trigger, Guid? requestedBy, string correlationId, DateTimeOffset startedAt)
    {
        Id = Guid.NewGuid();
        NetworkId = networkId;
        PatientId = patientId;
        Trigger = trigger;
        RequestedBy = requestedBy;
        CorrelationId = correlationId;
        Status = IntegrationRunStatus.Running;
        Coverage = CoverageStatus.None;
        StartedAt = startedAt;
    }

    public Guid Id { get; private set; }
    public string NetworkId { get; private set; }
    public Guid PatientId { get; private set; }
    public IntegrationTrigger Trigger { get; private set; }
    public Guid? RequestedBy { get; private set; }
    public string CorrelationId { get; private set; }
    public IntegrationRunStatus Status { get; private set; }
    public CoverageStatus Coverage { get; private set; }
    public DateTimeOffset StartedAt { get; private set; }
    public DateTimeOffset? FinishedAt { get; private set; }

    /// <summary>Technical reason when the run failed (a code, never clinical data).</summary>
    public string? FailureReason { get; private set; }

    public IReadOnlyCollection<SourceResult> SourceResults => _sourceResults.AsReadOnly();

    public static IntegrationRun Start(string networkId, Guid patientId, IntegrationTrigger trigger, Guid? requestedBy, string correlationId, DateTimeOffset startedAt)
    {
        if (string.IsNullOrWhiteSpace(networkId))
        {
            throw new ArgumentException("Network id is required.", nameof(networkId));
        }

        if (patientId == Guid.Empty)
        {
            throw new ArgumentException("Patient id is required.", nameof(patientId));
        }

        if (trigger == IntegrationTrigger.Manual && requestedBy is null)
        {
            throw new DomainException("REQUESTER_REQUIRED", "A manual run must record who requested it.");
        }

        return new IntegrationRun(networkId, patientId, trigger, requestedBy, correlationId, startedAt);
    }

    public void RecordSourceResult(SourceResult result)
    {
        EnsureRunning();
        if (_sourceResults.Any(existing => existing.SourceId == result.SourceId))
        {
            throw new DomainException("SOURCE_ALREADY_RECORDED", $"Source '{result.SourceId}' already has a result in this run.");
        }

        _sourceResults.Add(result);
    }

    /// <summary>
    /// Closes the run. Coverage is COMPLETE when every source responded, PARTIAL when only some did
    /// and NONE when no source responded ("no disponible" is never reported as clinical absence).
    /// </summary>
    public void Complete(int expectedSourceCount, DateTimeOffset finishedAt)
    {
        EnsureRunning();
        if (_sourceResults.Count != expectedSourceCount)
        {
            throw new DomainException("MISSING_SOURCE_RESULTS", "Every configured source must have a result before completing the run.");
        }

        var responded = _sourceResults.Count(result => result.Status == SourceStatus.Responded);
        Coverage = responded == 0
            ? CoverageStatus.None
            : responded == _sourceResults.Count ? CoverageStatus.Complete : CoverageStatus.Partial;
        Status = IntegrationRunStatus.Completed;
        FinishedAt = finishedAt;
    }

    public void Fail(string reason, DateTimeOffset finishedAt)
    {
        EnsureRunning();
        Status = IntegrationRunStatus.Failed;
        Coverage = CoverageStatus.None;
        FailureReason = reason;
        FinishedAt = finishedAt;
    }

    private void EnsureRunning()
    {
        if (Status != IntegrationRunStatus.Running)
        {
            throw new DomainException("RUN_NOT_RUNNING", "The integration run is already finished.");
        }
    }
}
