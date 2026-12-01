namespace SaludConecta.Integration.Domain.Shared;

/// <summary>Violation of a domain invariant. Messages never include clinical data.</summary>
public sealed class DomainException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}
