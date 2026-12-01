using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SaludConecta.Integration.Application.Abstractions;
using SaludConecta.Integration.Application.Ports;
using SaludConecta.Integration.Application.Preload;
using SaludConecta.Integration.Infrastructure.Persistence;

namespace SaludConecta.Integration.Infrastructure.Background;

/// <summary>Applies migrations (when enabled), registers the configured sources and resumes RUNNING runs.</summary>
public sealed class StartupInitializer(
    IServiceScopeFactory scopeFactory,
    IConfiguration configuration,
    ILogger<StartupInitializer> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<IntegrationDbContext>();
        if (configuration.GetValue("Database:MigrateOnStartup", true))
        {
            await context.Database.MigrateAsync(cancellationToken);
        }

        var catalog = scope.ServiceProvider.GetRequiredService<IClinicalSourceCatalog>();
        var stored = await context.ClinicalSources.ToListAsync(cancellationToken);
        foreach (var source in catalog.Sources)
        {
            var existing = stored.FirstOrDefault(candidate => candidate.Id == source.Id);
            if (existing is null)
            {
                context.ClinicalSources.Add(new Domain.Sources.ClinicalSource(source.Id, source.NetworkId, source.Name, source.EstablishmentId, source.BaseUrl));
            }
            else
            {
                existing.Update(source.Name, source.EstablishmentId, source.BaseUrl);
            }
        }

        await context.SaveChangesAsync(cancellationToken);

        var resume = scope.ServiceProvider.GetRequiredService<ICommandHandler<ResumeRunningRunsCommand, int>>();
        var resumed = await resume.HandleAsync(new ResumeRunningRunsCommand(), cancellationToken);
        logger.LogInformation("Integration service ready with {SourceCount} source(s); {Resumed} run(s) resumed", catalog.Sources.Count, resumed);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
