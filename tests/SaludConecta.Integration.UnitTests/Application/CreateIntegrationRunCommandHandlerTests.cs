using Moq;
using SaludConecta.Integration.Application.Errors;
using SaludConecta.Integration.Application.Ports;
using SaludConecta.Integration.Application.Runs;
using SaludConecta.Integration.Domain.Runs;
using SaludConecta.Integration.UnitTests.Fakes;

namespace SaludConecta.Integration.UnitTests.Application;

public sealed class CreateIntegrationRunCommandHandlerTests
{
    private static readonly Guid Luis = Guid.NewGuid();
    private static readonly Guid ConsentId = Guid.NewGuid();
    private readonly ApplicationHarness _harness = new();
    private readonly Mock<IAccessAuthorizationService> _authorization = new(MockBehavior.Strict);

    private CreateIntegrationRunCommandHandler Handler() =>
        new(_authorization.Object, _harness.Runs, _harness.Starter, _harness.Store, _harness.Queue, _harness.Correlation);

    private static CreateIntegrationRunCommand Command() => new(SeedData.RosaId, Luis, "PROFESSIONAL");

    private void Granted() =>
        _authorization.Setup(service => service.CheckAsync(
                new AuthorizationCheck(Luis, "PROFESSIONAL", SeedData.RosaId, "ALLERGIES"), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AuthorizationDecision(true, "CONSENT", ConsentId, null, null));

    [Fact]
    public async Task Should_RecordAccessCreateRunAndEnqueueIt_When_ProfessionalHasConsent()
    {
        Granted();
        _authorization.Setup(service => service.RecordAccessAsync(It.IsAny<AccessRecord>(), It.IsAny<CancellationToken>())).ReturnsAsync(Guid.NewGuid());

        var view = await Handler().HandleAsync(Command(), CancellationToken.None);

        Assert.Equal(IntegrationRunStatus.Running, view.Status);
        Assert.Equal(IntegrationTrigger.Manual, view.Trigger);
        Assert.Equal(CoverageStatus.None, view.Coverage);
        var run = Assert.Single(_harness.Store.Runs);
        Assert.Equal(Luis, run.RequestedBy);
        Assert.Equal("corr-test", run.CorrelationId);
        Assert.Equal([run.Id], _harness.Queue.Enqueued);
        _authorization.Verify(service => service.RecordAccessAsync(
            It.Is<AccessRecord>(record => record.ActorId == Luis && record.PatientId == SeedData.RosaId && record.Category == "ALLERGIES" &&
                                          record.LegalBasis == "CONSENT" && record.ConsentId == ConsentId && record.EmergencyAccessId == null),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Should_RejectWithoutAuditOrRun_When_ConsentServiceDeniesAccess()
    {
        _authorization.Setup(service => service.CheckAsync(It.IsAny<AuthorizationCheck>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AuthorizationDecision(false, null, null, null, "NO_CONSENT"));

        await Assert.ThrowsAsync<AccessDeniedException>(() => Handler().HandleAsync(Command(), CancellationToken.None));

        Assert.Empty(_harness.Store.Runs);
        Assert.Empty(_harness.Queue.Enqueued);
        _authorization.Verify(service => service.RecordAccessAsync(It.IsAny<AccessRecord>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Should_RejectAndNotCreateRun_When_AccessRecordIsNotConfirmed()
    {
        Granted();
        _authorization.Setup(service => service.RecordAccessAsync(It.IsAny<AccessRecord>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new DependencyUnavailableException("consent-service", "down"));

        await Assert.ThrowsAsync<DependencyUnavailableException>(() => Handler().HandleAsync(Command(), CancellationToken.None));

        Assert.Empty(_harness.Store.Runs);
        Assert.Empty(_harness.Queue.Enqueued);
    }

    [Fact]
    public async Task Should_ReturnConflict_When_PatientAlreadyHasRunningRun()
    {
        Granted();
        await _harness.Starter.TryStartAsync(SeedData.RosaId, IntegrationTrigger.ConsentGranted, null, "corr", CancellationToken.None);
        await _harness.Store.SaveChangesAsync(CancellationToken.None);

        await Assert.ThrowsAsync<ConflictException>(() => Handler().HandleAsync(Command(), CancellationToken.None));

        _authorization.Verify(service => service.RecordAccessAsync(It.IsAny<AccessRecord>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Should_UseEmergencyAsLegalBasis_When_AccessIsByEmergency()
    {
        var emergencyId = Guid.NewGuid();
        _authorization.Setup(service => service.CheckAsync(It.IsAny<AuthorizationCheck>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AuthorizationDecision(true, "EMERGENCY", null, emergencyId, null));
        _authorization.Setup(service => service.RecordAccessAsync(It.IsAny<AccessRecord>(), It.IsAny<CancellationToken>())).ReturnsAsync(Guid.NewGuid());

        await Handler().HandleAsync(Command(), CancellationToken.None);

        _authorization.Verify(service => service.RecordAccessAsync(
            It.Is<AccessRecord>(record => record.LegalBasis == "EMERGENCY" && record.EmergencyAccessId == emergencyId), It.IsAny<CancellationToken>()), Times.Once);
    }
}
