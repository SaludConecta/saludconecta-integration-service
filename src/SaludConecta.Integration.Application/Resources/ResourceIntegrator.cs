using Microsoft.Extensions.Logging;
using SaludConecta.Integration.Application.Abstractions;
using SaludConecta.Integration.Application.Documents;
using SaludConecta.Integration.Application.Events;
using SaludConecta.Integration.Application.Ports;
using SaludConecta.Integration.Domain.Documents;
using SaludConecta.Integration.Domain.Resources;
using SaludConecta.Integration.Domain.Sources;

namespace SaludConecta.Integration.Application.Resources;

/// <summary>
/// Stores normalized resources in the ODS applying the version rules (TS008) and keeps document metadata
/// and contents (TS023). Changes are tracked in the unit of work; the caller saves them.
/// </summary>
public sealed class ResourceIntegrator(
    IIntegratedResourceRepository resources,
    IDocumentContentRepository documents,
    DocumentContentFetcher contentFetcher,
    INetworkContext network,
    TimeProvider timeProvider,
    ILogger<ResourceIntegrator> logger)
{
    /// <summary>Integrates one source resource. Returns the change, or null when the version was already integrated.</summary>
    public async Task<IntegrationOutcome?> IntegrateAsync(Guid patientId, Guid runId, ClinicalSource source, SourceResource sourceResource, CancellationToken cancellationToken)
    {
        var normalized = sourceResource.Normalized
            ?? throw new ArgumentException("Only normalized resources can be integrated.", nameof(sourceResource));
        var now = timeProvider.GetUtcNow();
        var key = new SourceResourceKey(source.Id, sourceResource.FhirId, sourceResource.VersionId);

        var sameVersion = await resources.FindByKeyAsync(key, cancellationToken);
        if (sameVersion is not null)
        {
            if (sameVersion.Status == ResourceIntegrationStatus.IntegrityFailed)
            {
                sameVersion.RestoreFromSource(normalized.ContentJson, normalized.Provenance, now);
                logger.LogInformation("Restored resource {ResourceId} from source {SourceId} after an integrity discrepancy", sameVersion.Id, source.Id);
            }

            return null;
        }

        var previous = await resources.FindCurrentAsync(source.Id, sourceResource.FhirId, cancellationToken);
        previous?.Supersede();

        var integrated = IntegratedResource.Integrate(network.NetworkId, patientId, runId, key, normalized.ResourceType,
            normalized.ContentJson, normalized.Provenance, now);
        await resources.AddAsync(integrated, cancellationToken);

        DocumentContent? document = null;
        if (normalized.Document is { } documentMetadata)
        {
            document = DocumentContent.Register(network.NetworkId, integrated.Id, patientId, source.Id, sourceResource.FhirId,
                documentMetadata.DocumentKey, documentMetadata.RelatesToDocumentKey, documentMetadata.DocumentType, documentMetadata.ContentType, now);
            await documents.AddAsync(document, cancellationToken);
            await contentFetcher.PrefetchAsync(document, source, documentMetadata, cancellationToken);
        }

        var change = new ResourceChange(integrated.Id, integrated.ResourceType.ToContract(), previous is null ? "CREATED" : "UPDATED");
        return new IntegrationOutcome(change, document, previous?.Id);
    }

    /// <summary>
    /// Links counter-referrals with their referral by <c>relatesTo</c> → <c>masterIdentifier</c>, across every source.
    /// <paramref name="newDocuments"/> are the documents integrated in this run (not saved yet).
    /// </summary>
    public async Task<IReadOnlyList<DocumentsLinkedPayload>> LinkDocumentsAsync(Guid patientId, IReadOnlyList<DocumentContent> newDocuments, CancellationToken cancellationToken)
    {
        var links = new List<DocumentsLinkedPayload>();
        var now = timeProvider.GetUtcNow();
        var newIds = newDocuments.Select(document => document.DocumentId).ToHashSet();

        foreach (var counterReference in newDocuments.Where(document => document.RelatesToDocumentKey is not null))
        {
            var stored = await documents.ListCurrentByDocumentKeyAsync(patientId, counterReference.RelatesToDocumentKey!, cancellationToken);
            var reference = Prefer(newDocuments, stored).FirstOrDefault(counterReference.RelatesTo);
            if (reference is null)
            {
                continue;
            }

            counterReference.LinkToReference(reference.DocumentId, now);
            links.Add(new DocumentsLinkedPayload(patientId, reference.DocumentId, counterReference.DocumentId));
        }

        foreach (var reference in newDocuments.Where(document => document.DocumentKey is not null))
        {
            var dependents = await documents.ListCurrentRelatingToAsync(patientId, reference.DocumentKey!, cancellationToken);
            foreach (var counterReference in dependents.Where(dependent => !newIds.Contains(dependent.DocumentId) && dependent.RelatesTo(reference)))
            {
                if (newDocuments.Any(document => document.SourceId == counterReference.SourceId && document.FhirId == counterReference.FhirId))
                {
                    continue;
                }

                counterReference.LinkToReference(reference.DocumentId, now);
                links.Add(new DocumentsLinkedPayload(patientId, reference.DocumentId, counterReference.DocumentId));
            }
        }

        return links;
    }

    /// <summary>New versions of this run replace stored versions of the same source document.</summary>
    private static IEnumerable<DocumentContent> Prefer(IReadOnlyList<DocumentContent> newDocuments, IReadOnlyList<DocumentContent> stored) =>
        newDocuments.Concat(stored.Where(old => !newDocuments.Any(document => document.SourceId == old.SourceId && document.FhirId == old.FhirId)));
}

public sealed record IntegrationOutcome(ResourceChange Change, DocumentContent? Document, Guid? SupersededResourceId);
