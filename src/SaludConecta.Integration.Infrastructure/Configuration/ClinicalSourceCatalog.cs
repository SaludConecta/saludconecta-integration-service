using Microsoft.Extensions.Options;
using SaludConecta.Integration.Application.Abstractions;
using SaludConecta.Integration.Application.Ports;
using SaludConecta.Integration.Domain.Sources;

namespace SaludConecta.Integration.Infrastructure.Configuration;

/// <summary>Sources from <c>Fhir__Sources__N__*</c>.</summary>
public sealed class ClinicalSourceCatalog : IClinicalSourceCatalog
{
    public ClinicalSourceCatalog(IOptions<FhirOptions> options, INetworkContext network)
    {
        Sources = options.Value.Sources
            .Select(source => new ClinicalSource(source.Id, network.NetworkId, source.Name, source.EstablishmentId, source.BaseUrl))
            .ToList();
    }

    public IReadOnlyList<ClinicalSource> Sources { get; }

    public ClinicalSource? Find(string sourceId) => Sources.FirstOrDefault(source => source.Id == sourceId);
}

public sealed class NetworkContext(IOptions<NetworkOptions> options) : INetworkContext
{
    public string NetworkId => options.Value.Id;
}
