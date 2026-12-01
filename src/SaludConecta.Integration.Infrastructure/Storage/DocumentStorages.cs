using Microsoft.Extensions.Options;
using Minio;
using Minio.DataModel.Args;
using Minio.Exceptions;
using SaludConecta.Integration.Application.Ports;
using SaludConecta.Integration.Infrastructure.Configuration;

namespace SaludConecta.Integration.Infrastructure.Storage;

/// <summary>MinIO (S3 compatible) object storage. Locations are "s3://bucket/object".</summary>
public sealed class MinioDocumentStorage : IDocumentStorage
{
    private readonly IMinioClient _client;
    private readonly string _bucket;
    private readonly SemaphoreSlim _bucketLock = new(1, 1);
    private bool _bucketReady;

    public MinioDocumentStorage(IOptions<StorageOptions> options)
    {
        var settings = options.Value;
        var endpoint = new Uri(settings.Endpoint);
        _bucket = settings.Bucket;
        _client = new MinioClient()
            .WithEndpoint(endpoint.Host, endpoint.Port)
            .WithCredentials(settings.AccessKey, settings.SecretKey)
            .WithSSL(endpoint.Scheme == Uri.UriSchemeHttps)
            .Build();
    }

    public async Task<string> PutAsync(string objectName, byte[] content, string contentType, CancellationToken cancellationToken)
    {
        await EnsureBucketAsync(cancellationToken);
        using var stream = new MemoryStream(content, writable: false);
        await _client.PutObjectAsync(new PutObjectArgs()
            .WithBucket(_bucket)
            .WithObject(objectName)
            .WithStreamData(stream)
            .WithObjectSize(content.LongLength)
            .WithContentType(contentType), cancellationToken);
        return $"s3://{_bucket}/{objectName}";
    }

    public async Task<byte[]?> GetAsync(string location, CancellationToken cancellationToken)
    {
        var prefix = $"s3://{_bucket}/";
        if (!location.StartsWith(prefix, StringComparison.Ordinal))
        {
            return null;
        }

        using var buffer = new MemoryStream();
        try
        {
            await _client.GetObjectAsync(new GetObjectArgs()
                .WithBucket(_bucket)
                .WithObject(location[prefix.Length..])
                .WithCallbackStream((stream, token) => stream.CopyToAsync(buffer, token)), cancellationToken);
        }
        catch (Exception exception) when (exception is ObjectNotFoundException or BucketNotFoundException)
        {
            return null;
        }

        return buffer.ToArray();
    }

    private async Task EnsureBucketAsync(CancellationToken cancellationToken)
    {
        if (_bucketReady)
        {
            return;
        }

        await _bucketLock.WaitAsync(cancellationToken);
        try
        {
            if (!await _client.BucketExistsAsync(new BucketExistsArgs().WithBucket(_bucket), cancellationToken))
            {
                await _client.MakeBucketAsync(new MakeBucketArgs().WithBucket(_bucket), cancellationToken);
            }

            _bucketReady = true;
        }
        finally
        {
            _bucketLock.Release();
        }
    }
}

/// <summary>File-system storage for local development and tests. Locations are "file://relative/path".</summary>
public sealed class FileSystemDocumentStorage(IOptions<StorageOptions> options) : IDocumentStorage
{
    private const string Scheme = "file://";

    private string Root => Path.GetFullPath(options.Value.RootPath);

    public async Task<string> PutAsync(string objectName, byte[] content, string contentType, CancellationToken cancellationToken)
    {
        var path = Resolve(objectName);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllBytesAsync(path, content, cancellationToken);
        return Scheme + objectName;
    }

    public async Task<byte[]?> GetAsync(string location, CancellationToken cancellationToken)
    {
        if (!location.StartsWith(Scheme, StringComparison.Ordinal))
        {
            return null;
        }

        var path = Resolve(location[Scheme.Length..]);
        return File.Exists(path) ? await File.ReadAllBytesAsync(path, cancellationToken) : null;
    }

    private string Resolve(string objectName)
    {
        var path = Path.GetFullPath(Path.Combine(Root, objectName));
        if (!path.StartsWith(Root, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Invalid object name.");
        }

        return path;
    }
}
