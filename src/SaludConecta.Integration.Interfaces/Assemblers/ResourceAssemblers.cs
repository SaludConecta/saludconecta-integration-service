using System.Text.Json;
using SaludConecta.Integration.Application.Events;
using SaludConecta.Integration.Application.Runs;
using SaludConecta.Integration.Domain.Resources;
using SaludConecta.Integration.Interfaces.Resources;

namespace SaludConecta.Integration.Interfaces.Assemblers;

public static class IntegrationRunResourceAssembler
{
    public static IntegrationRunResource ToResource(IntegrationRunView run) =>
        new(run.RunId, run.PatientId, run.Trigger.ToContract(), run.Status.ToContract(), run.Coverage.ToContract(), run.StartedAt, run.FinishedAt);

    public static SourceResultResource ToResource(SourceResultView result) =>
        new(result.SourceId, result.Name, result.Status.ToContract(), result.ResourceCount, result.FinishedAt, result.ErrorCode);
}

public static class IntegrationStatusResourceAssembler
{
    public static IntegrationStatusResource ToResource(IntegrationStatusView status) =>
        new(status.PatientId, status.LastRunId, new CoverageResource(
            status.Coverage.ToContract(),
            status.LastUpdatedAt,
            status.Sources.Select(source => new SourceCoverageResource(source.SourceId, source.Name, ToContract(source.Status), source.LastUpdatedAt)).ToList()));

    private static string ToContract(SourceCoverageStatus status) => status switch
    {
        SourceCoverageStatus.Responded => "RESPONDED",
        SourceCoverageStatus.Error => "ERROR",
        SourceCoverageStatus.Updating => "UPDATING",
        _ => "UNAVAILABLE"
    };
}

public static class IntegratedResourceResourceAssembler
{
    public static IntegratedResourceResource ToResource(IntegratedResource resource)
    {
        using var content = JsonDocument.Parse(resource.Content);
        return new IntegratedResourceResource(
            resource.Id,
            resource.ResourceType.ToContract(),
            new SourceKeyResource(resource.SourceKey.SourceId, resource.SourceKey.FhirId, resource.SourceKey.VersionId),
            new ProvenanceResource(
                resource.Provenance.SourceId,
                resource.Provenance.EstablishmentId?.ToString(),
                resource.Provenance.EstablishmentName,
                resource.Provenance.RecordedAt,
                resource.Provenance.Author,
                resource.Provenance.ValidationStatus.ToContract()),
            content.RootElement.Clone(),
            resource.ContentHash,
            resource.IntegratedAt);
    }
}
