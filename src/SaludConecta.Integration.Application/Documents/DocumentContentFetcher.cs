using Microsoft.Extensions.Logging;
using SaludConecta.Integration.Application.Ports;
using SaludConecta.Integration.Domain.Documents;
using SaludConecta.Integration.Domain.Resources;
using SaludConecta.Integration.Domain.Sources;

namespace SaludConecta.Integration.Application.Documents;

/// <summary>Downloads document contents from the source and keeps them in object storage with their hash (TS023).</summary>
public sealed class DocumentContentFetcher(
    IFhirSourceGateway gateway,
    IDocumentStorage storage,
    TimeProvider timeProvider,
    ILogger<DocumentContentFetcher> logger)
{
    /// <summary>Preload: stores the content now if possible. On failure only the metadata stays (Pending).</summary>
    public async Task PrefetchAsync(DocumentContent document, ClinicalSource source, NormalizedDocument metadata, CancellationToken cancellationToken)
    {
        byte[]? content = metadata.InlineData;
        var contentType = metadata.ContentType;
        if (content is null)
        {
            var fetched = await gateway.FetchDocumentContentAsync(source, document.FhirId, cancellationToken);
            if (fetched.Status != SourceFetchStatus.Responded || fetched.Content is null)
            {
                logger.LogWarning("Content of document {DocumentId} not preloaded from source {SourceId}: {ErrorCode}", document.DocumentId, source.Id, fetched.ErrorCode);
                return;
            }

            content = fetched.Content;
            contentType = fetched.ContentType ?? contentType;
        }

        await TryStoreAsync(document, content, contentType, cancellationToken);
    }

    /// <summary>Stores the bytes; returns false (and keeps the document Pending) when storage fails.</summary>
    public async Task<bool> TryStoreAsync(DocumentContent document, byte[] content, string? contentType, CancellationToken cancellationToken)
    {
        var effectiveContentType = contentType ?? "application/octet-stream";
        try
        {
            var location = await storage.PutAsync($"{document.NetworkId}/{document.DocumentId}", content, effectiveContentType, cancellationToken);
            document.MarkStored(location, ContentHasher.ComputeBytes(content), content.LongLength, effectiveContentType, timeProvider.GetUtcNow());
            return true;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogWarning(exception, "Content of document {DocumentId} could not be stored", document.DocumentId);
            return false;
        }
    }
}
