using Microsoft.Extensions.Logging;
using SaludConecta.Integration.Application.Abstractions;
using SaludConecta.Integration.Application.Errors;
using SaludConecta.Integration.Application.Events;
using SaludConecta.Integration.Application.Ports;
using SaludConecta.Integration.Application.Resources;
using SaludConecta.Integration.Domain.Documents;
using SaludConecta.Integration.Domain.Runs;
using SaludConecta.Integration.Domain.Shared;
using SaludConecta.Integration.Domain.Sources;

namespace SaludConecta.Integration.Application.Runs;

/// <summary>Executes a RUNNING integration run: reads every source, verifies identity and stores the ODS copy.</summary>
public sealed record ExecuteIntegrationRunCommand(Guid RunId);

public sealed class ExecuteIntegrationRunCommandHandler(
    IIntegrationRunRepository runs,
    IPatientIdentityProvider identityProvider,
    IClinicalSourceCatalog catalog,
    IFhirSourceGateway gateway,
    ResourceIntegrator integrator,
    IOutbox outbox,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider,
    ILogger<ExecuteIntegrationRunCommandHandler> logger) : ICommandHandler<ExecuteIntegrationRunCommand, Unit>
{
    public const string PatientNotFound = "PATIENT_NOT_FOUND";
    public const string UnsupportedDocumentType = "UNSUPPORTED_DOCUMENT_TYPE";
    public const string IdentityProviderUnavailable = "IDENTITY_PROVIDER_UNAVAILABLE";

    public async Task<Unit> HandleAsync(ExecuteIntegrationRunCommand command, CancellationToken cancellationToken)
    {
        var run = await runs.FindAsync(command.RunId, cancellationToken);
        if (run is null || run.Status != IntegrationRunStatus.Running)
        {
            return Unit.Value;
        }

        Domain.Patients.PatientIdentity? identity;
        try
        {
            identity = await identityProvider.FindAsync(run.PatientId, cancellationToken);
        }
        catch (DependencyUnavailableException)
        {
            await FailAsync(run, IdentityProviderUnavailable, cancellationToken);
            return Unit.Value;
        }

        if (identity is null)
        {
            await FailAsync(run, PatientNotFound, cancellationToken);
            return Unit.Value;
        }

        if (identity.IdentifierSystem is null)
        {
            await FailAsync(run, UnsupportedDocumentType, cancellationToken);
            return Unit.Value;
        }

        var sources = catalog.Sources;
        var fetches = await Task.WhenAll(sources.Select(source => FetchAsync(source, identity, cancellationToken)));

        var changes = new List<ResourceChange>();
        var newDocuments = new List<DocumentContent>();
        foreach (var (source, result) in sources.Zip(fetches))
        {
            var finishedAt = timeProvider.GetUtcNow();
            if (result.Status != SourceFetchStatus.Responded)
            {
                var errorCode = result.ErrorCode ?? "SOURCE_FAILURE";
                if (result.Status == SourceFetchStatus.Unavailable)
                {
                    run.RecordSourceResult(SourceResult.Unavailable(source.Id, source.Name, errorCode, finishedAt));
                    outbox.Add(IntegrationEventTypes.SourceUnavailable, new SourceUnavailablePayload(run.PatientId, run.Id, source.Id, finishedAt), run.CorrelationId);
                }
                else
                {
                    run.RecordSourceResult(SourceResult.Error(source.Id, source.Name, errorCode, finishedAt));
                }

                logger.LogWarning("Source {SourceId} did not respond for run {RunId}: {ErrorCode}", source.Id, run.Id, errorCode);
                continue;
            }

            var accepted = await IntegrateSourceAsync(run, source, identity, result, changes, newDocuments, cancellationToken);
            run.RecordSourceResult(SourceResult.Responded(source.Id, source.Name, accepted, timeProvider.GetUtcNow()));
        }

        var links = await integrator.LinkDocumentsAsync(run.PatientId, newDocuments, cancellationToken);
        run.Complete(sources.Count, timeProvider.GetUtcNow());

        outbox.Add(IntegrationEventTypes.ResourcesIntegrated,
            new ResourcesIntegratedPayload(run.PatientId, run.Id, run.Coverage.ToContract(), changes), run.CorrelationId);
        foreach (var link in links)
        {
            outbox.Add(IntegrationEventTypes.DocumentsLinked, link, run.CorrelationId);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        logger.LogInformation("Run {RunId} completed with coverage {Coverage} and {ChangeCount} changes", run.Id, run.Coverage, changes.Count);
        return Unit.Value;
    }

    private async Task<int> IntegrateSourceAsync(
        IntegrationRun run,
        ClinicalSource source,
        Domain.Patients.PatientIdentity identity,
        SourceFetchResult result,
        List<ResourceChange> changes,
        List<DocumentContent> newDocuments,
        CancellationToken cancellationToken)
    {
        // TS006: only patients whose identifier matches type and number are associated.
        var matchingPatients = result.Patients
            .Where(patient => identity.Matches(patient.Identifiers))
            .Select(patient => patient.FhirId)
            .ToHashSet(StringComparer.Ordinal);
        var discardedPatients = result.Patients.Count - matchingPatients.Count;
        if (discardedPatients > 0)
        {
            logger.LogWarning("Discarded {Count} patient record(s) from source {SourceId} in run {RunId}: IDENTITY_MISMATCH", discardedPatients, source.Id, run.Id);
        }

        var accepted = 0;
        foreach (var resource in result.Resources)
        {
            if (resource.Normalized is null)
            {
                logger.LogInformation("Skipped unsupported resource {ResourceType}/{FhirId} from source {SourceId}", resource.FhirResourceType, resource.FhirId, source.Id);
                continue;
            }

            if (resource.PatientFhirId is null || !matchingPatients.Contains(resource.PatientFhirId))
            {
                logger.LogWarning("Discarded resource {ResourceType}/{FhirId} from source {SourceId}: IDENTITY_MISMATCH", resource.FhirResourceType, resource.FhirId, source.Id);
                continue;
            }

            accepted++;
            var outcome = await integrator.IntegrateAsync(run.PatientId, run.Id, source, resource, cancellationToken);
            if (outcome is null)
            {
                continue;
            }

            changes.Add(outcome.Change);
            if (outcome.Document is not null)
            {
                newDocuments.Add(outcome.Document);
            }
        }

        return accepted;
    }

    private async Task<SourceFetchResult> FetchAsync(ClinicalSource source, Domain.Patients.PatientIdentity identity, CancellationToken cancellationToken)
    {
        try
        {
            return await gateway.FetchPatientRecordAsync(source, identity, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            logger.LogError(exception, "Unexpected failure reading source {SourceId}", source.Id);
            return SourceFetchResult.Failed(SourceFetchStatus.Error, "UNEXPECTED_SOURCE_FAILURE");
        }
    }

    private async Task FailAsync(IntegrationRun run, string reason, CancellationToken cancellationToken)
    {
        run.Fail(reason, timeProvider.GetUtcNow());
        await unitOfWork.SaveChangesAsync(cancellationToken);
        logger.LogWarning("Run {RunId} failed: {Reason}", run.Id, reason);
    }
}

/// <summary>Marks a run as FAILED after an unexpected error (used by the background worker in a fresh scope).</summary>
public sealed record FailIntegrationRunCommand(Guid RunId, string Reason);

public sealed class FailIntegrationRunCommandHandler(IIntegrationRunRepository runs, IUnitOfWork unitOfWork, TimeProvider timeProvider)
    : ICommandHandler<FailIntegrationRunCommand, Unit>
{
    public async Task<Unit> HandleAsync(FailIntegrationRunCommand command, CancellationToken cancellationToken)
    {
        var run = await runs.FindAsync(command.RunId, cancellationToken);
        if (run is { Status: IntegrationRunStatus.Running })
        {
            run.Fail(command.Reason, timeProvider.GetUtcNow());
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }

        return Unit.Value;
    }
}
