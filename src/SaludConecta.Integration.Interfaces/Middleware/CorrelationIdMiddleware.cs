using SaludConecta.Integration.Infrastructure.Http;

namespace SaludConecta.Integration.Interfaces.Middleware;

/// <summary>Reads or creates <c>X-Correlation-Id</c>, returns it and adds it to the log scope.</summary>
public sealed class CorrelationIdMiddleware(RequestDelegate next, ILogger<CorrelationIdMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        var incoming = context.Request.Headers[CorrelationContext.HeaderName].ToString();
        var correlationId = IsValid(incoming) ? incoming : Guid.NewGuid().ToString();
        using var correlationScope = CorrelationContext.Begin(correlationId);
        using var logScope = logger.BeginScope(new Dictionary<string, object> { ["CorrelationId"] = correlationId });
        context.Response.OnStarting(() =>
        {
            context.Response.Headers[CorrelationContext.HeaderName] = correlationId;
            return Task.CompletedTask;
        });
        await next(context);
    }

    private static bool IsValid(string value) =>
        !string.IsNullOrWhiteSpace(value) && value.Length <= 128 && value.All(character => char.IsLetterOrDigit(character) || character is '-' or '_');
}
