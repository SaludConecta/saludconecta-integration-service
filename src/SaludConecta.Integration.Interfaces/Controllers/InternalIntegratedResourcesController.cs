using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SaludConecta.Integration.Application.Abstractions;
using SaludConecta.Integration.Application.Documents;
using SaludConecta.Integration.Application.Resources;
using SaludConecta.Integration.Domain.Resources;
using SaludConecta.Integration.Interfaces.Assemblers;
using SaludConecta.Integration.Interfaces.Resources;
using SaludConecta.Integration.Interfaces.Security;

namespace SaludConecta.Integration.Interfaces.Controllers;

[ApiController]
[Route("internal/v1")]
[Authorize(Policy = Policies.Service)]
public sealed class InternalIntegratedResourcesController : ControllerBase
{
    /// <summary>Recursos normalizados verificados por hash (TS007, TS008, TS022).</summary>
    [HttpGet("patients/{patientId:guid}/integrated-resources")]
    [Produces("application/json")]
    [ProducesResponseType<IReadOnlyList<IntegratedResourceResource>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<IntegratedResourceResource>>> GetIntegratedResourcesAsync(
        Guid patientId,
        [FromQuery] string? type,
        [FromQuery] DateTimeOffset? updatedSince,
        [FromServices] IQueryHandler<GetIntegratedResourcesQuery, IReadOnlyList<IntegratedResource>> handler,
        CancellationToken cancellationToken)
    {
        ClinicalResourceType? resourceType = null;
        if (!string.IsNullOrWhiteSpace(type))
        {
            if (!Enum.TryParse<ClinicalResourceType>(type, ignoreCase: false, out var parsed) || !Enum.IsDefined(parsed))
            {
                ModelState.AddModelError(nameof(type), "Tipo de recurso no soportado.");
                return ValidationProblem(ModelState);
            }

            resourceType = parsed;
        }

        var resources = await handler.HandleAsync(new GetIntegratedResourcesQuery(patientId, resourceType, updatedSince), cancellationToken);
        return Ok(resources.Select(IntegratedResourceResourceAssembler.ToResource).ToList());
    }

    /// <summary>Contenido de un documento, desde la caché o desde la fuente (TS023).</summary>
    [HttpGet("documents/{documentId:guid}/content")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType<Microsoft.AspNetCore.Mvc.ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<Microsoft.AspNetCore.Mvc.ProblemDetails>(StatusCodes.Status503ServiceUnavailable, "application/problem+json")]
    public async Task<IActionResult> GetDocumentContentAsync(
        Guid documentId,
        [FromServices] IQueryHandler<GetDocumentContentQuery, DocumentContentView> handler,
        CancellationToken cancellationToken)
    {
        var document = await handler.HandleAsync(new GetDocumentContentQuery(documentId), cancellationToken);
        return File(document.Content, document.ContentType);
    }
}
