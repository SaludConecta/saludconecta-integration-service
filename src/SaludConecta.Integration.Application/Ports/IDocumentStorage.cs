namespace SaludConecta.Integration.Application.Ports;

/// <summary>Object storage for document contents (MinIO / S3, or the file system in local tests).</summary>
public interface IDocumentStorage
{
    /// <summary>Stores the bytes and returns their location.</summary>
    Task<string> PutAsync(string objectName, byte[] content, string contentType, CancellationToken cancellationToken);

    /// <summary>Returns the bytes, or null when the object does not exist.</summary>
    Task<byte[]?> GetAsync(string location, CancellationToken cancellationToken);
}
