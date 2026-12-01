namespace SaludConecta.Integration.Domain.Documents;

/// <summary>Content of a DocumentReference (PDF or image) and where it is stored (TS023).</summary>
public sealed class DocumentContent
{
    private DocumentContent()
    {
        NetworkId = string.Empty;
        SourceId = string.Empty;
        FhirId = string.Empty;
    }

    private DocumentContent(string networkId, Guid documentId, Guid patientId, string sourceId, string fhirId,
        string? documentKey, string? relatesToDocumentKey, ClinicalDocumentType? documentType, string? contentType, DateTimeOffset now)
    {
        Id = Guid.NewGuid();
        NetworkId = networkId;
        DocumentId = documentId;
        PatientId = patientId;
        SourceId = sourceId;
        FhirId = fhirId;
        DocumentKey = documentKey;
        RelatesToDocumentKey = relatesToDocumentKey;
        DocumentType = documentType;
        ContentType = contentType;
        Status = DocumentContentStatus.Pending;
        UpdatedAt = now;
    }

    public Guid Id { get; private set; }
    public string NetworkId { get; private set; }

    /// <summary>Id of the integrated DocumentReference (the <c>documentId</c> of the API).</summary>
    public Guid DocumentId { get; private set; }

    public Guid PatientId { get; private set; }
    public string SourceId { get; private set; }
    public string FhirId { get; private set; }

    /// <summary><c>masterIdentifier.value</c>: global id of the document across sources.</summary>
    public string? DocumentKey { get; private set; }

    /// <summary><c>relatesTo[0].target.identifier.value</c>: key of the document this one relates to.</summary>
    public string? RelatesToDocumentKey { get; private set; }

    public ClinicalDocumentType? DocumentType { get; private set; }
    public string? ContentType { get; private set; }
    public string? StorageLocation { get; private set; }
    public string? ContentHash { get; private set; }
    public long? SizeBytes { get; private set; }
    public DocumentContentStatus Status { get; private set; }

    /// <summary>For a counter-referral: the referral document it was linked to.</summary>
    public Guid? LinkedReferenceDocumentId { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public static DocumentContent Register(string networkId, Guid documentId, Guid patientId, string sourceId, string fhirId,
        string? documentKey, string? relatesToDocumentKey, ClinicalDocumentType? documentType, string? contentType, DateTimeOffset now) =>
        new(networkId, documentId, patientId, sourceId, fhirId, documentKey, relatesToDocumentKey, documentType, contentType, now);

    public void MarkStored(string storageLocation, string contentHash, long sizeBytes, string contentType, DateTimeOffset now)
    {
        StorageLocation = storageLocation;
        ContentHash = contentHash;
        SizeBytes = sizeBytes;
        ContentType = contentType;
        Status = DocumentContentStatus.Stored;
        UpdatedAt = now;
    }

    public void MarkUnavailable(DateTimeOffset now)
    {
        if (Status == DocumentContentStatus.Stored)
        {
            return;
        }

        Status = DocumentContentStatus.Unavailable;
        UpdatedAt = now;
    }

    /// <summary>Drops a cached copy whose bytes no longer match the stored hash, so it is fetched again.</summary>
    public void DiscardCachedCopy(DateTimeOffset now)
    {
        StorageLocation = null;
        ContentHash = null;
        SizeBytes = null;
        Status = DocumentContentStatus.Pending;
        UpdatedAt = now;
    }

    /// <summary>True when this document points to a document key (e.g. a counter-referral to its referral).</summary>
    public bool RelatesTo(DocumentContent other) =>
        RelatesToDocumentKey is not null && other.DocumentKey is not null &&
        string.Equals(RelatesToDocumentKey, other.DocumentKey, StringComparison.Ordinal) &&
        other.DocumentId != DocumentId;

    public void LinkToReference(Guid referenceDocumentId, DateTimeOffset now)
    {
        LinkedReferenceDocumentId = referenceDocumentId;
        UpdatedAt = now;
    }
}
