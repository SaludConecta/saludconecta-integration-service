using SaludConecta.Integration.Domain.Documents;

namespace SaludConecta.Integration.UnitTests.Domain;

public sealed class DocumentContentTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 15, 0, 0, TimeSpan.Zero);

    private static DocumentContent Document(string sourceId, string? key, string? relatesTo, ClinicalDocumentType type) =>
        DocumentContent.Register("ris-test", Guid.NewGuid(), Guid.NewGuid(), sourceId, "d-" + key, key, relatesTo, type, "application/pdf", Now);

    [Fact]
    public void Should_RelateCounterReferralToReferral_When_RelatesToMatchesMasterIdentifierOfAnotherSource()
    {
        var referral = Document("fuente-a", "REF-2026-0001", null, ClinicalDocumentType.Referral);
        var counterReferral = Document("fuente-b", "CREF-2026-0001", "REF-2026-0001", ClinicalDocumentType.CounterReferral);

        Assert.True(counterReferral.RelatesTo(referral));
        Assert.False(referral.RelatesTo(counterReferral));
    }

    [Fact]
    public void Should_KeepStoredCopy_When_SourceLaterDoesNotRespond()
    {
        var document = Document("fuente-a", "EPI-1", null, ClinicalDocumentType.DischargeSummary);
        document.MarkStored("memory://x", new string('a', 64), 10, "application/pdf", Now);

        document.MarkUnavailable(Now);

        Assert.Equal(DocumentContentStatus.Stored, document.Status);
    }

    [Fact]
    public void Should_BeUnavailable_When_NotCachedAndSourceDoesNotRespond()
    {
        var document = Document("fuente-a", "EPI-1", null, ClinicalDocumentType.DischargeSummary);

        document.MarkUnavailable(Now);

        Assert.Equal(DocumentContentStatus.Unavailable, document.Status);
    }
}
