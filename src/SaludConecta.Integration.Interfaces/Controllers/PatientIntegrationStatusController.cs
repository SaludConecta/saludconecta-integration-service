using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SaludConecta.Integration.Application.Abstractions;
using SaludConecta.Integration.Application.Runs;
using SaludConecta.Integration.Interfaces.Assemblers;
using SaludConecta.Integration.Interfaces.Resources;
using SaludConecta.Integration.Interfaces.Security;

namespace SaludConecta.Integration.Interfaces.Controllers;

[ApiController]
[Route("api/v1/patients/{patientId:guid}/integration-status")]
[Authorize(Policy = Policies.Professional)]
[Produces("application/json")]
public sealed class PatientIntegrationStatusController : ControllerBase
{
    /// <summary>Última cobertura del paciente (US014).</summary>
    [HttpGet]
    [ProducesResponseType<IntegrationStatusResource>(StatusCodes.Status200OK)]
    public async Task<ActionResult<IntegrationStatusResource>> GetAsync(
        Guid patientId,
        [FromServices] IQueryHandler<GetPatientIntegrationStatusQuery, IntegrationStatusView> handler,
        CancellationToken cancellationToken)
    {
        var status = await handler.HandleAsync(new GetPatientIntegrationStatusQuery(patientId), cancellationToken);
        return Ok(IntegrationStatusResourceAssembler.ToResource(status));
    }
}
