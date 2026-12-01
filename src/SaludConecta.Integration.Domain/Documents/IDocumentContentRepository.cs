namespace SaludConecta.Integration.Domain.Documents;

public interface IDocumentContentRepository
{
    Task AddAsync(DocumentContent document, CancellationToken cancellationToken);
    Task<DocumentContent?> FindByDocumentIdAsync(Guid documentId, CancellationToken cancellationToken);

    /// <summary>Current documents of the patient (any source) whose <c>masterIdentifier</c> is the given key.</summary>
    Task<IReadOnlyList<DocumentContent>> ListCurrentByDocumentKeyAsync(Guid patientId, string documentKey, CancellationToken cancellationToken);

    /// <summary>Current documents of the patient (any source) whose <c>relatesTo</c> points to the given key.</summary>
    Task<IReadOnlyList<DocumentContent>> ListCurrentRelatingToAsync(Guid patientId, string documentKey, CancellationToken cancellationToken);
}
