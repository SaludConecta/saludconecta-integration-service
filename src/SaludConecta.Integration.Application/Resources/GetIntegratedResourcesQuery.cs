using Microsoft.Extensions.Logging;
using SaludConecta.Integration.Application.Abstractions;
using SaludConecta.Integration.Application.Events;
using SaludConecta.Integration.Application.Ports;
using SaludConecta.Integration.Domain.Resources;
using SaludConecta.Integration.Domain.Shared;

namespace SaludConecta.Integration.Application.Resources;

/// <summary>Current normalized resources of a patient for internal consumers (CCC, Alerts).</summary>
public sealed record GetIntegratedResourcesQuery(Guid PatientId, ClinicalResourceType? ResourceType, DateTimeOffset? UpdatedSince);

/// <summary>
/// Serves only resources whose content still matches its hash (TS022). A mismatch excludes the resource,
/// publishes <c>IntegrityDiscrepancyDetectedEvent</c> and asks the source for it again.
/// </summary>
public sealed class GetIntegratedResourcesQueryHandler(
    IIntegratedResourceRepository resources,
    IOutbox outbox,
    IUnitOfWork unitOfWork,
    IIntegrityRepairQueue repairQueue,
    ICorrelationContext correlation,
    TimeProvider timeProvider,
    ILogger<GetIntegratedResourcesQueryHandler> logger) : IQueryHandler<GetIntegratedResourcesQuery, IReadOnlyList<IntegratedResource>>
{
    public async Task<IReadOnlyList<IntegratedResource>> HandleAsync(GetIntegratedResourcesQuery query, CancellationToken cancellationToken)
    {
        var current = await resources.ListCurrentByPatientAsync(query.PatientId, query.ResourceType, query.UpdatedSince, cancellationToken);
        var verified = new List<IntegratedResource>(current.Count);
        var discrepancies = new List<IntegratedResource>();
        foreach (var resource in current)
        {
            if (resource.HasIntactContent())
            {
                verified.Add(resource);
                continue;
            }

            resource.MarkIntegrityFailed();
            discrepancies.Add(resource);
            outbox.Add(IntegrationEventTypes.IntegrityDiscrepancyDetected,
                new IntegrityDiscrepancyDetectedPayload(resource.PatientId, resource.Id, resource.ResourceType.ToContract(), timeProvider.GetUtcNow()),
                correlation.CorrelationId);
            logger.LogWarning("Integrity discrepancy in resource {ResourceId} of source {SourceId}; excluded and requested again", resource.Id, resource.SourceKey.SourceId);
        }

        if (discrepancies.Count > 0)
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
            foreach (var resource in discrepancies)
            {
                repairQueue.Enqueue(resource.Id);
            }
        }

        return verified;
    }
}
