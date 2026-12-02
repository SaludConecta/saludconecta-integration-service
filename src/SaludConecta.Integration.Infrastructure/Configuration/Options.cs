using System.ComponentModel.DataAnnotations;

namespace SaludConecta.Integration.Infrastructure.Configuration;

public sealed class FhirOptions
{
    public const string SectionName = "Fhir";

    public List<FhirSourceOptions> Sources { get; set; } = [];

    /// <summary>Per-attempt timeout for each source (5 s by default).</summary>
    public TimeSpan AttemptTimeout { get; set; } = TimeSpan.FromSeconds(5);

    public int MaxRetryAttempts { get; set; } = 2;

    public int PageSize { get; set; } = 100;

    /// <summary>Calls observed in the sampling window before the circuit breaker can open.</summary>
    public int CircuitBreakerMinimumThroughput { get; set; } = 5;

    public TimeSpan CircuitBreakerBreakDuration { get; set; } = TimeSpan.FromSeconds(15);
}

public sealed class FhirSourceOptions
{
    [Required] public string Id { get; set; } = string.Empty;
    [Required] public string Name { get; set; } = string.Empty;
    [Required] public string BaseUrl { get; set; } = string.Empty;
    public Guid EstablishmentId { get; set; }
}

public sealed class NetworkOptions
{
    public const string SectionName = "Network";

    public string Id { get; set; } = "ris-lima-norte-demo";
}

public sealed class ServicesOptions
{
    public const string SectionName = "Services";

    public string Iam { get; set; } = string.Empty;
    public string Consent { get; set; } = string.Empty;
}

public sealed class ServiceClientOptions
{
    public const string SectionName = "ServiceClient";

    public string ClientId { get; set; } = string.Empty;
    public string ClientSecret { get; set; } = string.Empty;
}

public sealed class RabbitMqOptions
{
    public const string SectionName = "RabbitMq";

    public bool Enabled { get; set; } = true;
    public string Host { get; set; } = "localhost";
    public int Port { get; set; } = 5672;
    public string Username { get; set; } = "guest";
    public string Password { get; set; } = "guest";
    /// <summary>Broker virtual host. Hosted brokers such as CloudAMQP use one per account.</summary>
    public string VirtualHost { get; set; } = "/";
    /// <summary>Connect with TLS (AMQPS, usually port 5671), as hosted brokers require.</summary>
    public bool UseTls { get; set; }
    public string Exchange { get; set; } = "saludconecta.events";
    public string ServiceName { get; set; } = "integration-service";
    public TimeSpan OutboxPollingInterval { get; set; } = TimeSpan.FromSeconds(2);
    public int MaxDeliveryAttempts { get; set; } = 3;
}

public sealed class StorageOptions
{
    public const string SectionName = "Storage";

    /// <summary><c>Minio</c> (default, S3 compatible) or <c>FileSystem</c>.</summary>
    public string Provider { get; set; } = "Minio";
    public string Endpoint { get; set; } = "http://localhost:9000";
    public string AccessKey { get; set; } = string.Empty;
    public string SecretKey { get; set; } = string.Empty;
    public string Bucket { get; set; } = "clinical-documents";
    public string RootPath { get; set; } = "document-store";
}

public sealed class SyncOptions
{
    public const string SectionName = "Sync";

    public bool Enabled { get; set; } = true;
    public TimeSpan Interval { get; set; } = TimeSpan.FromHours(6);
}
