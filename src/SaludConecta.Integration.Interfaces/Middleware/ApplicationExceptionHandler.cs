using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using SaludConecta.Integration.Application.Errors;
using SaludConecta.Integration.Domain.Shared;

namespace SaludConecta.Integration.Interfaces.Middleware;

/// <summary>Translates application errors into ProblemDetails (RFC 9457). Never exposes clinical data or stack traces.</summary>
public sealed class ApplicationExceptionHandler(IProblemDetailsService problemDetailsService, ILogger<ApplicationExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        var (status, title, detail) = exception switch
        {
            ResourceNotFoundException error => (StatusCodes.Status404NotFound, "No encontrado", error.Message),
            AccessDeniedException error => (StatusCodes.Status403Forbidden, "Sin permiso", error.Message),
            ConflictException error => (StatusCodes.Status409Conflict, "Conflicto con el estado actual", error.Message),
            DocumentUnavailableException error => (StatusCodes.Status503ServiceUnavailable, "Información no disponible", error.Message),
            DependencyUnavailableException => (StatusCodes.Status503ServiceUnavailable, "Servicio externo no disponible",
                "Un servicio requerido no respondió. La operación no se realizó."),
            DomainException error => (StatusCodes.Status409Conflict, "Conflicto con el estado actual", error.Message),
            BadHttpRequestException => (StatusCodes.Status400BadRequest, "Solicitud inválida", "La solicitud no es válida."),
            _ => (StatusCodes.Status500InternalServerError, "Error interno", "Ocurrió un error inesperado.")
        };

        if (status >= 500)
        {
            logger.LogError("Request failed with {StatusCode} ({ExceptionType})", status, exception.GetType().Name);
        }

        httpContext.Response.StatusCode = status;
        var problem = new ProblemDetails { Status = status, Title = title, Detail = detail, Instance = httpContext.Request.Path };
        return await problemDetailsService.TryWriteAsync(new ProblemDetailsContext { HttpContext = httpContext, ProblemDetails = problem, Exception = exception });
    }
}
