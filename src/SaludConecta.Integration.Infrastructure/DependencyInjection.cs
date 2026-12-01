using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http.Resilience;
using Microsoft.Extensions.Options;
using Polly;
using SaludConecta.Integration.Application.Abstractions;
using SaludConecta.Integration.Application.Ports;
using SaludConecta.Integration.Domain.Documents;
using SaludConecta.Integration.Domain.Resources;
using SaludConecta.Integration.Domain.Runs;
using SaludConecta.Integration.Domain.Shared;
using SaludConecta.Integration.Domain.Sync;
using SaludConecta.Integration.Infrastructure.Background;
using SaludConecta.Integration.Infrastructure.Configuration;
using SaludConecta.Integration.Infrastructure.Fhir;
using SaludConecta.Integration.Infrastructure.Http;
using SaludConecta.Integration.Infrastructure.Messaging;
using SaludConecta.Integration.Infrastructure.Persistence;
using SaludConecta.Integration.Infrastructure.Persistence.Repositories;
using SaludConecta.Integration.Infrastructure.Storage;

namespace SaludConecta.Integration.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<FhirOptions>(configuration.GetSection(FhirOptions.SectionName));
        services.Configure<NetworkOptions>(configuration.GetSection(NetworkOptions.SectionName));
        services.Configure<ServicesOptions>(configuration.GetSection(ServicesOptions.SectionName));
        services.Configure<ServiceClientOptions>(configuration.GetSection(ServiceClientOptions.SectionName));
        services.Configure<RabbitMqOptions>(configuration.GetSection(RabbitMqOptions.SectionName));
        services.Configure<StorageOptions>(configuration.GetSection(StorageOptions.SectionName));
        services.Configure<SyncOptions>(configuration.GetSection(SyncOptions.SectionName));

        services.AddSingleton<ICorrelationContext, CorrelationContext>();
        services.AddSingleton<INetworkContext, NetworkContext>();
        services.AddSingleton<IClinicalSourceCatalog, ClinicalSourceCatalog>();

        services.AddDbContext<IntegrationDbContext>(options =>
            options.UseNpgsql(configuration.GetConnectionString("Default"),
                npgsql => npgsql.MigrationsHistoryTable("__ef_migrations_history")));
        services.AddScoped<IUnitOfWork, UnitOfWork>();
        services.AddScoped<IOutbox, EfOutbox>();
        services.AddScoped<IInbox, EfInbox>();
        services.AddScoped<IIntegrationRunRepository, IntegrationRunRepository>();
        services.AddScoped<IIntegratedResourceRepository, IntegratedResourceRepository>();
        services.AddScoped<IDocumentContentRepository, DocumentContentRepository>();
        services.AddScoped<ISyncSubscriptionRepository, SyncSubscriptionRepository>();

        AddHttpClients(services, configuration);
        AddStorage(services, configuration);

        services.AddSingleton<IntegrationRunQueue>();
        services.AddSingleton<IIntegrationRunQueue>(provider => provider.GetRequiredService<IntegrationRunQueue>());
        services.AddSingleton<IntegrityRepairQueue>();
        services.AddSingleton<IIntegrityRepairQueue>(provider => provider.GetRequiredService<IntegrityRepairQueue>());

        services.AddHostedService<StartupInitializer>();
        services.AddHostedService<IntegrationRunWorker>();
        services.AddHostedService<IntegrityRepairWorker>();
        services.AddHostedService<ScheduledSyncService>();

        services.AddSingleton<RabbitMqConnectionProvider>();
        if (configuration.GetValue($"{RabbitMqOptions.SectionName}:Enabled", true))
        {
            services.AddHostedService<OutboxPublisherService>();
            services.AddHostedService<ConsentEventsConsumerService>();
        }

        return services;
    }

    private static void AddHttpClients(IServiceCollection services, IConfiguration configuration)
    {
        services.AddTransient<CorrelationIdHandler>();
        services.AddTransient<ServiceTokenHandler>();
        services.AddSingleton<ServiceTokenProvider>();

        services.AddHttpClient(FhirSourceGateway.HttpClientName)
            .AddHttpMessageHandler<CorrelationIdHandler>()
            .AddStandardResilienceHandler()
            .Configure((options, provider) =>
            {
                var fhir = provider.GetRequiredService<IOptions<FhirOptions>>().Value;
                options.AttemptTimeout.Timeout = fhir.AttemptTimeout;
                options.Retry.MaxRetryAttempts = Math.Max(1, fhir.MaxRetryAttempts);
                options.Retry.BackoffType = DelayBackoffType.Exponential;
                options.Retry.Delay = TimeSpan.FromMilliseconds(200);
                options.Retry.ShouldHandle = fhir.MaxRetryAttempts == 0 ? _ => PredicateResult.False() : options.Retry.ShouldHandle;
                options.TotalRequestTimeout.Timeout = fhir.AttemptTimeout * (fhir.MaxRetryAttempts + 1) + TimeSpan.FromSeconds(2);
                options.CircuitBreaker.SamplingDuration = TimeSpan.FromSeconds(Math.Max(30, fhir.AttemptTimeout.TotalSeconds * 2));
                options.CircuitBreaker.MinimumThroughput = fhir.CircuitBreakerMinimumThroughput;
                options.CircuitBreaker.BreakDuration = fhir.CircuitBreakerBreakDuration;
            })
            .SelectPipelineByAuthority();
        services.AddScoped<IFhirSourceGateway, FhirSourceGateway>();

        services.AddHttpClient(ServiceTokenProvider.HttpClientName, (provider, client) =>
                client.BaseAddress = BaseAddress(provider.GetRequiredService<IOptions<ServicesOptions>>().Value.Iam))
            .AddHttpMessageHandler<CorrelationIdHandler>()
            .AddStandardResilienceHandler();
        services.AddHttpClient(IamPatientIdentityProvider.HttpClientName, (provider, client) =>
                client.BaseAddress = BaseAddress(provider.GetRequiredService<IOptions<ServicesOptions>>().Value.Iam))
            .AddHttpMessageHandler<CorrelationIdHandler>()
            .AddHttpMessageHandler<ServiceTokenHandler>()
            .AddStandardResilienceHandler();
        services.AddHttpClient(ConsentAccessAuthorizationService.HttpClientName, (provider, client) =>
                client.BaseAddress = BaseAddress(provider.GetRequiredService<IOptions<ServicesOptions>>().Value.Consent))
            .AddHttpMessageHandler<CorrelationIdHandler>()
            .AddHttpMessageHandler<ServiceTokenHandler>()
            // An access record must never be duplicated by a retry.
            .AddStandardResilienceHandler(options => options.Retry.DisableForUnsafeHttpMethods());
        services.AddScoped<IPatientIdentityProvider, IamPatientIdentityProvider>();
        services.AddScoped<IAccessAuthorizationService, ConsentAccessAuthorizationService>();
    }

    private static void AddStorage(IServiceCollection services, IConfiguration configuration)
    {
        var provider = configuration.GetValue($"{StorageOptions.SectionName}:Provider", "Minio");
        if (string.Equals(provider, "FileSystem", StringComparison.OrdinalIgnoreCase))
        {
            services.AddSingleton<IDocumentStorage, FileSystemDocumentStorage>();
        }
        else
        {
            services.AddSingleton<IDocumentStorage, MinioDocumentStorage>();
        }
    }

    private static Uri? BaseAddress(string url) =>
        string.IsNullOrWhiteSpace(url) ? null : new Uri(url.TrimEnd('/') + "/");
}
