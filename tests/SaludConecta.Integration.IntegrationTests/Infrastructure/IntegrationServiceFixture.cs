using System.Net.Http.Headers;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using Npgsql;
using Testcontainers.PostgreSql;
using Testcontainers.RabbitMq;

namespace SaludConecta.Integration.IntegrationTests.Infrastructure;

/// <summary>
/// Real PostgreSQL 16, RabbitMQ and MinIO (Testcontainers), the service in memory, fake FHIR sources from the seed bundles
/// and fake IAM / C&amp;T. Shared by every integration test (they run sequentially).
/// </summary>
public sealed class IntegrationServiceFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:16")
        .WithDatabase("integration_db")
        .WithUsername("integration_user")
        .WithPassword("integration_test")
        .Build();

    private readonly RabbitMqContainer _rabbitMq = new RabbitMqBuilder("rabbitmq:4-management")
        .WithUsername("saludconecta")
        .WithPassword("saludconecta_test")
        .Build();

    // MinIO no longer publishes images on Docker Hub; Chainguard's build is the same server. It needs root to write /data.
    private const string MinioUser = "saludconecta";
    private const string MinioPassword = "saludconecta_test";
    private readonly IContainer _minio = new ContainerBuilder("cgr.dev/chainguard/minio:latest")
        .WithCreateParameterModifier(parameters => parameters.User = "0")
        .WithEnvironment("MINIO_ROOT_USER", MinioUser)
        .WithEnvironment("MINIO_ROOT_PASSWORD", MinioPassword)
        .WithCommand("server", "/data")
        .WithPortBinding(9000, true)
        .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(request => request.ForPort(9000).ForPath("/minio/health/live")))
        .Build();

    public FakeExternalServices External { get; } = new();
    public TestTokens Tokens { get; } = new();
    public RabbitMqEventListener Events { get; } = new();
    public WebApplicationFactory<Program> Factory { get; private set; } = null!;
    public string DatabaseConnectionString => _postgres.GetConnectionString();

    public async Task InitializeAsync()
    {
        await Task.WhenAll(_postgres.StartAsync(), _rabbitMq.StartAsync(), _minio.StartAsync());
        await Events.StartAsync(_rabbitMq.GetConnectionString());
        External.Reset();

        var rabbitUri = new Uri(_rabbitMq.GetConnectionString());
        var settings = new Dictionary<string, string>
        {
            ["ConnectionStrings:Default"] = _postgres.GetConnectionString(),
            ["RabbitMq:Host"] = rabbitUri.Host,
            ["RabbitMq:Port"] = rabbitUri.Port.ToString(),
            ["RabbitMq:Username"] = "saludconecta",
            ["RabbitMq:Password"] = "saludconecta_test",
            ["RabbitMq:OutboxPollingInterval"] = "00:00:00.300",
            ["Services:Iam"] = $"http://{FakeExternalServices.IamHost}",
            ["Services:Consent"] = $"http://{FakeExternalServices.ConsentHost}",
            ["ServiceClient:ClientId"] = "integration-service",
            ["ServiceClient:ClientSecret"] = "test-secret",
            ["Auth:JwksUrl"] = string.Empty,
            ["Fhir:AttemptTimeout"] = "00:00:03",
            ["Fhir:MaxRetryAttempts"] = "0",
            ["Fhir:CircuitBreakerMinimumThroughput"] = "100000",
            ["Fhir:Sources:0:Id"] = "fuente-a",
            ["Fhir:Sources:0:Name"] = "C.S. Santa Rosa",
            ["Fhir:Sources:0:BaseUrl"] = "http://fuente-a.test/fhir",
            ["Fhir:Sources:0:EstablishmentId"] = "11111111-0000-0000-0000-000000000001",
            ["Fhir:Sources:1:Id"] = "fuente-b",
            ["Fhir:Sources:1:Name"] = "Hospital Regional",
            ["Fhir:Sources:1:BaseUrl"] = "http://fuente-b.test/fhir",
            ["Fhir:Sources:1:EstablishmentId"] = "11111111-0000-0000-0000-000000000002",
            ["Storage:Provider"] = "Minio",
            ["Storage:Endpoint"] = $"http://{_minio.Hostname}:{_minio.GetMappedPublicPort(9000)}",
            ["Storage:AccessKey"] = MinioUser,
            ["Storage:SecretKey"] = MinioPassword,
            ["Storage:Bucket"] = "clinical-documents",
            ["Sync:Enabled"] = "false"
        };

        Factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            foreach (var (key, value) in settings)
            {
                builder.UseSetting(key, value);
            }

            builder.ConfigureLogging(logging => logging.SetMinimumLevel(LogLevel.Warning));
            builder.ConfigureTestServices(services =>
            {
                services.ConfigureHttpClientDefaults(client => client.ConfigurePrimaryHttpMessageHandler(() => External));
                services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
                {
                    options.ConfigurationManager = null;
                    options.TokenValidationParameters.IssuerSigningKey = Tokens.SigningKey;
                });
            });
        });

        // Starts the host: migrations, sources, background workers and RabbitMQ consumers.
        _ = Factory.Server;
        await WaitForConsumerQueuesAsync();
    }

    public HttpClient CreateClient(string? token = null)
    {
        var client = Factory.CreateClient();
        if (token is not null)
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return client;
    }

    /// <summary>Clean database, fresh fake sources and no captured events.</summary>
    public async Task ResetAsync()
    {
        External.Reset();
        await using var connection = new NpgsqlConnection(DatabaseConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            "TRUNCATE integration_runs, source_results, integrated_resources, document_contents, sync_subscriptions, outbox_messages, inbox_messages", connection);
        await command.ExecuteNonQueryAsync();
        Events.Clear();
    }

    public async Task<T?> ScalarAsync<T>(string sql, params (string Name, object Value)[] parameters)
    {
        await using var connection = new NpgsqlConnection(DatabaseConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        var result = await command.ExecuteScalarAsync();
        return result is null or DBNull ? default : (T)Convert.ChangeType(result, Nullable.GetUnderlyingType(typeof(T)) ?? typeof(T));
    }

    public async Task<int> ExecuteAsync(string sql, params (string Name, object Value)[] parameters)
    {
        await using var connection = new NpgsqlConnection(DatabaseConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        return await command.ExecuteNonQueryAsync();
    }

    private async Task WaitForConsumerQueuesAsync()
    {
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (DateTime.UtcNow < deadline)
        {
            var result = await _rabbitMq.ExecAsync(["rabbitmqctl", "list_queues", "name"]);
            if (result.Stdout.Contains("integration-service.consent-granted", StringComparison.Ordinal) &&
                result.Stdout.Contains("integration-service.emergency-access-granted", StringComparison.Ordinal))
            {
                return;
            }

            await Task.Delay(500);
        }

        throw new TimeoutException("The service did not declare its RabbitMQ queues.");
    }

    public async Task DisposeAsync()
    {
        await Factory.DisposeAsync();
        await Events.DisposeAsync();
        await Task.WhenAll(_postgres.DisposeAsync().AsTask(), _rabbitMq.DisposeAsync().AsTask(), _minio.DisposeAsync().AsTask());
    }
}

[CollectionDefinition(Name)]
public sealed class IntegrationCollection : ICollectionFixture<IntegrationServiceFixture>
{
    public const string Name = "integration-service";
}
