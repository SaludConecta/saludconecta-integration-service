using Microsoft.Extensions.DependencyInjection;
using SaludConecta.Integration.Application.Abstractions;
using SaludConecta.Integration.Application.Documents;
using SaludConecta.Integration.Application.Preload;
using SaludConecta.Integration.Application.Resources;
using SaludConecta.Integration.Application.Runs;
using SaludConecta.Integration.Domain.Resources;

namespace SaludConecta.Integration.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddSingleton(TimeProvider.System);
        services.AddScoped<IntegrationRunStarter>();
        services.AddScoped<ResourceIntegrator>();
        services.AddScoped<DocumentContentFetcher>();

        services.AddScoped<ICommandHandler<CreateIntegrationRunCommand, IntegrationRunView>, CreateIntegrationRunCommandHandler>();
        services.AddScoped<ICommandHandler<ExecuteIntegrationRunCommand, Unit>, ExecuteIntegrationRunCommandHandler>();
        services.AddScoped<ICommandHandler<FailIntegrationRunCommand, Unit>, FailIntegrationRunCommandHandler>();
        services.AddScoped<ICommandHandler<RepairIntegratedResourceCommand, bool>, RepairIntegratedResourceCommandHandler>();
        services.AddScoped<ICommandHandler<PreloadPatientCommand, Guid?>, PreloadPatientCommandHandler>();
        services.AddScoped<ICommandHandler<RunScheduledSyncCommand, int>, RunScheduledSyncCommandHandler>();
        services.AddScoped<ICommandHandler<ResumeRunningRunsCommand, int>, ResumeRunningRunsCommandHandler>();

        services.AddScoped<IQueryHandler<GetIntegrationRunQuery, IntegrationRunView>, GetIntegrationRunQueryHandler>();
        services.AddScoped<IQueryHandler<GetIntegrationRunSourcesQuery, IReadOnlyList<SourceResultView>>, GetIntegrationRunSourcesQueryHandler>();
        services.AddScoped<IQueryHandler<GetPatientIntegrationStatusQuery, IntegrationStatusView>, GetPatientIntegrationStatusQueryHandler>();
        services.AddScoped<IQueryHandler<GetIntegratedResourcesQuery, IReadOnlyList<IntegratedResource>>, GetIntegratedResourcesQueryHandler>();
        services.AddScoped<IQueryHandler<GetDocumentContentQuery, DocumentContentView>, GetDocumentContentQueryHandler>();
        return services;
    }
}
