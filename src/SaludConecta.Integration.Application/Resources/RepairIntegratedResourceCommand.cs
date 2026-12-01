using Microsoft.Extensions.Logging;
using SaludConecta.Integration.Application.Abstractions;
using SaludConecta.Integration.Application.Ports;
using SaludConecta.Integration.Domain.Resources;
using SaludConecta.Integration.Domain.Shared;

namespace SaludConecta.Integration.Application.Resources;

/// <summary>Reads again from the source a resource whose ODS copy failed the hash check (TS022).</summary>
public sealed record RepairIntegratedResourceCommand(Guid ResourceId);

public sealed class RepairIntegratedResourceCommandHandler(
    IIntegratedResourceRepository resources,
    IClinicalSourceCatalog catalog,
    IFhirSourceGateway gateway,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider,
    ILogger<RepairIntegratedResourceCommandHandler> logger) : ICommandHandler<RepairIntegratedResourceCommand, bool>
{
    /// <summary>Returns true when the copy was restored.</summary>
    public async Task<bool> HandleAsync(RepairIntegratedResourceCommand command, CancellationToken cancellationToken)
    {
        var resource = await resources.FindAsync(command.ResourceId, cancellationToken);
        if (resource is not { Status: ResourceIntegrationStatus.IntegrityFailed })
        {
            return false;
        }

        var source = catalog.Find(resource.SourceKey.SourceId);
        if (source is null)
        {
            return false;
        }

        var fetched = await gateway.FetchResourceAsync(source, resource.ResourceType, resource.SourceKey.FhirId, cancellationToken);
        if (fetched is not { Status: SourceFetchStatus.Responded, Resource.Normalized: { } normalized })
        {
            logger.LogWarning("Resource {ResourceId} could not be read again from source {SourceId}: {ErrorCode}; it stays excluded", resource.Id, source.Id, fetched.ErrorCode);
            return false;
        }

        if (fetched.Resource.VersionId != resource.SourceKey.VersionId)
        {
            // A newer version exists: the next integration run stores it and supersedes this copy.
            logger.LogInformation("Resource {ResourceId} has a newer version at source {SourceId}; it stays excluded until the next run", resource.Id, source.Id);
            return false;
        }

        resource.RestoreFromSource(normalized.ContentJson, normalized.Provenance, timeProvider.GetUtcNow());
        await unitOfWork.SaveChangesAsync(cancellationToken);
        logger.LogInformation("Resource {ResourceId} restored from source {SourceId}", resource.Id, source.Id);
        return true;
    }
}
