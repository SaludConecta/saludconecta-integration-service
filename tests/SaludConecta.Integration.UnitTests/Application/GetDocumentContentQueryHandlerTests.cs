using Microsoft.Extensions.Logging.Abstractions;
using SaludConecta.Integration.Application.Documents;
using SaludConecta.Integration.Application.Errors;
using SaludConecta.Integration.Application.Ports;
using SaludConecta.Integration.Domain.Documents;
using SaludConecta.Integration.UnitTests.Fakes;

namespace SaludConecta.Integration.UnitTests.Application;

public sealed class GetDocumentContentQueryHandlerTests
{
    private readonly ApplicationHarness _harness = new();

    private GetDocumentContentQueryHandler Handler() =>
        new(_harness.Documents, _harness.Storage, _harness.Catalog, _harness.Gateway, _harness.Fetcher, _harness.Store, _harness.Time,
            NullLogger<GetDocumentContentQueryHandler>.Instance);

    private async Task<DocumentContent> EpicrisisAsync()
    {
        _harness.BothSourcesRespondForRosa();
        await _harness.RunForRosaAsync();
        return _harness.Store.Documents.Single(document => document.DocumentKey == "EPI-2026-0001");
    }

    [Fact]
    public async Task Should_ServeCachedCopy_When_ContentWasPreloaded()
    {
        var document = await EpicrisisAsync();
        _harness.Gateway.Calls.Clear();

        var content = await Handler().HandleAsync(new GetDocumentContentQuery(document.DocumentId), CancellationToken.None);

        Assert.Equal("application/pdf", content.ContentType);
        Assert.StartsWith("%PDF", System.Text.Encoding.ASCII.GetString(content.Content, 0, 4));
        Assert.Empty(_harness.Gateway.Calls);
    }

    [Fact]
    public async Task Should_ReportNotAvailable_When_ContentIsNotCachedAndSourceDoesNotRespond()
    {
        var document = await EpicrisisAsync();
        _harness.Storage.Objects.Clear();

        await Assert.ThrowsAsync<DocumentUnavailableException>(() => Handler().HandleAsync(new GetDocumentContentQuery(document.DocumentId), CancellationToken.None));

        Assert.Equal(DocumentContentStatus.Unavailable, document.Status);
        Assert.Contains("document:fuente-b:d-rosa-epi-1", _harness.Gateway.Calls);
    }

    [Fact]
    public async Task Should_FetchFromSourceAndCache_When_ContentIsNotCached()
    {
        var document = await EpicrisisAsync();
        _harness.Storage.Objects.Clear();
        var pdf = "%PDF-1.3 ficticio"u8.ToArray();
        _harness.Gateway.DocumentContents[("fuente-b", "d-rosa-epi-1")] = DocumentFetchResult.Retrieved(pdf, "application/pdf");

        var content = await Handler().HandleAsync(new GetDocumentContentQuery(document.DocumentId), CancellationToken.None);

        Assert.Equal(pdf, content.Content);
        Assert.Equal(DocumentContentStatus.Stored, document.Status);
        Assert.Single(_harness.Storage.Objects);
    }

    [Fact]
    public async Task Should_ReturnNotFound_When_DocumentDoesNotExist()
    {
        await Assert.ThrowsAsync<ResourceNotFoundException>(() => Handler().HandleAsync(new GetDocumentContentQuery(Guid.NewGuid()), CancellationToken.None));
    }
}
