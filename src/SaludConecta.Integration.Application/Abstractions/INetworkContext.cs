namespace SaludConecta.Integration.Application.Abstractions;

/// <summary>Network (tenant) the service instance works for. The MVP uses a single network.</summary>
public interface INetworkContext
{
    string NetworkId { get; }
}
