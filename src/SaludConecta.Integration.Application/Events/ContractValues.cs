using SaludConecta.Integration.Domain.Resources;
using SaludConecta.Integration.Domain.Runs;

namespace SaludConecta.Integration.Application.Events;

/// <summary>Wire values used by the contracts (OpenAPI and events).</summary>
public static class ContractValues
{
    public static string ToContract(this CoverageStatus coverage) => coverage switch
    {
        CoverageStatus.Complete => "COMPLETE",
        CoverageStatus.Partial => "PARTIAL",
        _ => "NONE"
    };

    public static string ToContract(this IntegrationRunStatus status) => status switch
    {
        IntegrationRunStatus.Running => "RUNNING",
        IntegrationRunStatus.Completed => "COMPLETED",
        _ => "FAILED"
    };

    public static string ToContract(this IntegrationTrigger trigger) => trigger switch
    {
        IntegrationTrigger.Manual => "MANUAL",
        IntegrationTrigger.ConsentGranted => "CONSENT_GRANTED",
        IntegrationTrigger.Emergency => "EMERGENCY",
        _ => "SCHEDULED"
    };

    public static string ToContract(this SourceStatus status) => status switch
    {
        SourceStatus.Responded => "RESPONDED",
        SourceStatus.Unavailable => "UNAVAILABLE",
        _ => "ERROR"
    };

    public static string ToContract(this ValidationStatus status) => status switch
    {
        ValidationStatus.Validated => "VALIDATED",
        ValidationStatus.NotValidated => "NOT_VALIDATED",
        _ => "UNKNOWN"
    };

    public static string ToContract(this ClinicalResourceType type) => type.ToString();
}
