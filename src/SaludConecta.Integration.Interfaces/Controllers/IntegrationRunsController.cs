using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SaludConecta.Integration.Application.Abstractions;
using SaludConecta.Integration.Application.Runs;
using SaludConecta.Integration.Interfaces.Assemblers;
using SaludConecta.Integration.Interfaces.Resources;
using SaludConecta.Integration.Interfaces.Security;

namespace SaludConecta.Integration.Interfaces.Controllers;

[ApiController]
[Route("api/v1/integration-runs")]
[Authorize(Policy = Policies.Professional)]
[Produces("application/json")]
public sealed class IntegrationRunsController : ControllerBase
{
    /// <summary>Actualizar datos del paciente desde las fuentes (US013). Asíncrono: responde 202.</summary>
    [HttpPost]
    [ProducesResponseType<IntegrationRunResource>(StatusCodes.Status202Accepted)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<IActionResult> CreateAsync(
        [FromBody] CreateIntegrationRunResource resource,
        [FromServices] ICommandHandler<CreateIntegrationRunCommand, IntegrationRunView> handler,
        CancellationToken cancellationToken)
    {
        if (resource.PatientId is not { } patientId || patientId == Guid.Empty)
        {
            ModelState.AddModelError(nameof(resource.PatientId), "patientId es obligatorio.");
            return ValidationProblem(ModelState);
        }

        if (!Guid.TryParse(User.FindFirstValue("sub"), out var actorId))
        {
            return Forbid();
        }

        var run = await handler.HandleAsync(new CreateIntegrationRunCommand(patientId, actorId, Roles.Professional), cancellationToken);
        return Accepted($"/api/v1/integration-runs/{run.RunId}", IntegrationRunResourceAssembler.ToResource(run));
    }

    /// <summary>Estado de una actualización (US013).</summary>
    [HttpGet("{runId:guid}")]
    [ProducesResponseType<IntegrationRunResource>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<ActionResult<IntegrationRunResource>> GetAsync(
        Guid runId,
        [FromServices] IQueryHandler<GetIntegrationRunQuery, IntegrationRunView> handler,
        CancellationToken cancellationToken)
    {
        var run = await handler.HandleAsync(new GetIntegrationRunQuery(runId), cancellationToken);
        return Ok(IntegrationRunResourceAssembler.ToResource(run));
    }

    /// <summary>Estado por fuente (US014).</summary>
    [HttpGet("{runId:guid}/sources")]
    [ProducesResponseType<IReadOnlyList<SourceResultResource>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<ActionResult<IReadOnlyList<SourceResultResource>>> GetSourcesAsync(
        Guid runId,
        [FromServices] IQueryHandler<GetIntegrationRunSourcesQuery, IReadOnlyList<SourceResultView>> handler,
        CancellationToken cancellationToken)
    {
        var sources = await handler.HandleAsync(new GetIntegrationRunSourcesQuery(runId), cancellationToken);
        return Ok(sources.Select(IntegrationRunResourceAssembler.ToResource).ToList());
    }
}
