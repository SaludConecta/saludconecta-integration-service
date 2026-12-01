namespace SaludConecta.Integration.Application.Abstractions;

/// <summary>Correlation id of the current request or message (header <c>X-Correlation-Id</c>).</summary>
public interface ICorrelationContext
{
    string CorrelationId { get; }
}
