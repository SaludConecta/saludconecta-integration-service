using Microsoft.Extensions.Logging;
using SaludConecta.Integration.Application.Abstractions;
using SaludConecta.Integration.Application.Errors;
using SaludConecta.Integration.Application.Ports;
using SaludConecta.Integration.Domain.Documents;
using SaludConecta.Integration.Domain.Resources;
using SaludConecta.Integration.Domain.Shared;

namespace SaludConecta.Integration.Application.Documents;

public sealed record GetDocumentContentQuery(Guid DocumentId);

public sealed record DocumentContentView(byte[] Content, string ContentType);

/// <summary>Document content from the cache, or from the source when it is not cached (TS023).</summary>
public sealed class GetDocumentContentQueryHandler(
    IDocumentContentRepository documents,
    IDocumentStorage storage,
    IClinicalSourceCatalog catalog,
    IFhirSourceGateway gateway,
    DocumentContentFetcher fetcher,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider,
    ILogger<GetDocumentContentQueryHandler> logger) : IQueryHandler<GetDocumentContentQuery, DocumentContentView>
{
    public const string NotAvailableMessage = "El documento no está disponible: no hay copia y la fuente no respondió.";

    public async Task<DocumentContentView> HandleAsync(GetDocumentContentQuery query, CancellationToken cancellationToken)
    {
        var document = await documents.FindByDocumentIdAsync(query.DocumentId, cancellationToken)
            ?? throw new ResourceNotFoundException("El documento no existe.");

        if (document is { Status: DocumentContentStatus.Stored, StorageLocation: { } location, ContentHash: { } hash, ContentType: { } contentType })
        {
            var cached = await ReadCachedAsync(location, cancellationToken);
            if (cached is not null && ContentHasher.ComputeBytes(cached) == hash)
            {
                return new DocumentContentView(cached, contentType);
            }

            logger.LogWarning("Cached copy of document {DocumentId} is missing or does not match its hash; reading the source", document.DocumentId);
            document.DiscardCachedCopy(timeProvider.GetUtcNow());
        }

        var source = catalog.Find(document.SourceId);
        var fetched = source is null
            ? DocumentFetchResult.Failed(SourceFetchStatus.Error, "SOURCE_NOT_CONFIGURED")
            : await gateway.FetchDocumentContentAsync(source, document.FhirId, cancellationToken);
        if (fetched is not { Status: SourceFetchStatus.Responded, Content: { } content })
        {
            document.MarkUnavailable(timeProvider.GetUtcNow());
            await unitOfWork.SaveChangesAsync(cancellationToken);
            logger.LogWarning("Document {DocumentId} not available from source {SourceId}: {ErrorCode}", document.DocumentId, document.SourceId, fetched.ErrorCode);
            throw new DocumentUnavailableException(NotAvailableMessage);
        }

        var effectiveContentType = fetched.ContentType ?? document.ContentType ?? "application/octet-stream";
        await fetcher.TryStoreAsync(document, content, effectiveContentType, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return new DocumentContentView(content, effectiveContentType);
    }

    private async Task<byte[]?> ReadCachedAsync(string location, CancellationToken cancellationToken)
    {
        try
        {
            return await storage.GetAsync(location, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogWarning(exception, "Object storage could not be read");
            return null;
        }
    }
}
