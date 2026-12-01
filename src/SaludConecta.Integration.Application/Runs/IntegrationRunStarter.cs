using SaludConecta.Integration.Application.Abstractions;
using SaludConecta.Integration.Domain.Runs;

namespace SaludConecta.Integration.Application.Runs;

/// <summary>Creates a RUNNING integration run when the patient has none in progress. The caller saves and enqueues it.</summary>
public sealed class IntegrationRunStarter(IIntegrationRunRepository runs, INetworkContext network, TimeProvider timeProvider)
{
    public async Task<IntegrationRun?> TryStartAsync(Guid patientId, IntegrationTrigger trigger, Guid? requestedBy, string correlationId, CancellationToken cancellationToken)
    {
        if (await runs.HasRunningRunAsync(patientId, cancellationToken))
        {
            return null;
        }

        var run = IntegrationRun.Start(network.NetworkId, patientId, trigger, requestedBy, correlationId, timeProvider.GetUtcNow());
        await runs.AddAsync(run, cancellationToken);
        return run;
    }
}
