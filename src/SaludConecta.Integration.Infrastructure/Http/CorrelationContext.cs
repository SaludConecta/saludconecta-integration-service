using SaludConecta.Integration.Application.Abstractions;

namespace SaludConecta.Integration.Infrastructure.Http;

/// <summary>Correlation id flowing with the async context (request, consumed message or background work).</summary>
public sealed class CorrelationContext : ICorrelationContext
{
    public const string HeaderName = "X-Correlation-Id";

    private static readonly AsyncLocal<string?> Current = new();

    public string CorrelationId => Current.Value ??= Guid.NewGuid().ToString();

    public static IDisposable Begin(string? correlationId)
    {
        var previous = Current.Value;
        Current.Value = string.IsNullOrWhiteSpace(correlationId) ? Guid.NewGuid().ToString() : correlationId;
        return new Scope(previous);
    }

    private sealed class Scope(string? previous) : IDisposable
    {
        public void Dispose() => Current.Value = previous;
    }
}

/// <summary>Propagates <c>X-Correlation-Id</c> to outgoing calls.</summary>
public sealed class CorrelationIdHandler(ICorrelationContext correlation) : DelegatingHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (!request.Headers.Contains(CorrelationContext.HeaderName))
        {
            request.Headers.TryAddWithoutValidation(CorrelationContext.HeaderName, correlation.CorrelationId);
        }

        return base.SendAsync(request, cancellationToken);
    }
}
