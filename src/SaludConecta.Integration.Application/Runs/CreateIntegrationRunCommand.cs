using SaludConecta.Integration.Application.Abstractions;
using SaludConecta.Integration.Application.Errors;
using SaludConecta.Integration.Application.Ports;
using SaludConecta.Integration.Domain.Runs;
using SaludConecta.Integration.Domain.Shared;

namespace SaludConecta.Integration.Application.Runs;

/// <summary>Manual update requested by a professional (US013).</summary>
public sealed record CreateIntegrationRunCommand(Guid PatientId, Guid ActorId, string Role);

public sealed class CreateIntegrationRunCommandHandler(
    IAccessAuthorizationService authorization,
    IIntegrationRunRepository runs,
    IntegrationRunStarter starter,
    IUnitOfWork unitOfWork,
    IIntegrationRunQueue queue,
    ICorrelationContext correlation) : ICommandHandler<CreateIntegrationRunCommand, IntegrationRunView>
{
    /// <summary>
    /// C&amp;T checks one category per call. ALLERGIES is the category present both in consent and emergency scopes,
    /// so it represents "may access this patient's clinical information" for a run that covers every category.
    /// </summary>
    public const string AuthorizationCategory = "ALLERGIES";

    public const string AccessDescription = "Actualización de la información del paciente desde las fuentes";

    public async Task<IntegrationRunView> HandleAsync(CreateIntegrationRunCommand command, CancellationToken cancellationToken)
    {
        var decision = await authorization.CheckAsync(
            new AuthorizationCheck(command.ActorId, command.Role, command.PatientId, AuthorizationCategory),
            cancellationToken);
        if (!decision.IsGranted)
        {
            throw new AccessDeniedException("ACCESS_NOT_AUTHORIZED", "No tiene un consentimiento ni un acceso de emergencia vigente sobre el paciente.");
        }

        if (await runs.HasRunningRunAsync(command.PatientId, cancellationToken))
        {
            throw new ConflictException("RUN_ALREADY_RUNNING", "Ya hay una actualización en curso para este paciente.");
        }

        var legalBasis = decision.LegalBasis
            ?? throw new DependencyUnavailableException("consent-service", "La autorización no indicó la base legal del acceso.");
        await authorization.RecordAccessAsync(
            new AccessRecord(command.ActorId, command.Role, command.PatientId, AuthorizationCategory, AccessDescription, [],
                legalBasis, decision.ConsentId, decision.EmergencyAccessId),
            cancellationToken);

        var run = await starter.TryStartAsync(command.PatientId, IntegrationTrigger.Manual, command.ActorId, correlation.CorrelationId, cancellationToken)
            ?? throw new ConflictException("RUN_ALREADY_RUNNING", "Ya hay una actualización en curso para este paciente.");
        await unitOfWork.SaveChangesAsync(cancellationToken);
        queue.Enqueue(run.Id);
        return IntegrationRunView.From(run);
    }
}
