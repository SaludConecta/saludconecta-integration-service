using SaludConecta.Integration.Domain.Sources;

namespace SaludConecta.Integration.Application.Ports;

/// <summary>Configured FHIR sources of the network.</summary>
public interface IClinicalSourceCatalog
{
    IReadOnlyList<ClinicalSource> Sources { get; }

    ClinicalSource? Find(string sourceId);
}
