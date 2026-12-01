using SaludConecta.Integration.Domain.Runs;
using SaludConecta.Integration.Domain.Shared;

namespace SaludConecta.Integration.UnitTests.Domain;

public sealed class IntegrationRunTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 15, 0, 0, TimeSpan.Zero);

    private static IntegrationRun NewRun() =>
        IntegrationRun.Start("ris-test", Guid.NewGuid(), IntegrationTrigger.Manual, Guid.NewGuid(), "corr", Now);

    [Fact]
    public void Should_StartRunningWithNoCoverage_When_Created()
    {
        var run = NewRun();

        Assert.Equal(IntegrationRunStatus.Running, run.Status);
        Assert.Equal(CoverageStatus.None, run.Coverage);
        Assert.Null(run.FinishedAt);
    }

    [Fact]
    public void Should_HaveCompleteCoverage_When_EverySourceResponded()
    {
        var run = NewRun();
        run.RecordSourceResult(SourceResult.Responded("fuente-a", "A", 10, Now));
        run.RecordSourceResult(SourceResult.Responded("fuente-b", "B", 5, Now));

        run.Complete(2, Now);

        Assert.Equal(IntegrationRunStatus.Completed, run.Status);
        Assert.Equal(CoverageStatus.Complete, run.Coverage);
    }

    [Fact]
    public void Should_HavePartialCoverage_When_SomeSourceDidNotRespond()
    {
        var run = NewRun();
        run.RecordSourceResult(SourceResult.Responded("fuente-a", "A", 10, Now));
        run.RecordSourceResult(SourceResult.Unavailable("fuente-b", "B", "TIMEOUT", Now));

        run.Complete(2, Now);

        Assert.Equal(CoverageStatus.Partial, run.Coverage);
        Assert.Contains(run.SourceResults, result => result is { SourceId: "fuente-b", Status: SourceStatus.Unavailable, ErrorCode: "TIMEOUT" });
    }

    [Fact]
    public void Should_HaveNoCoverage_When_NoSourceResponded()
    {
        var run = NewRun();
        run.RecordSourceResult(SourceResult.Unavailable("fuente-a", "A", "TIMEOUT", Now));
        run.RecordSourceResult(SourceResult.Error("fuente-b", "B", "HTTP_400", Now));

        run.Complete(2, Now);

        Assert.Equal(IntegrationRunStatus.Completed, run.Status);
        Assert.Equal(CoverageStatus.None, run.Coverage);
    }

    [Fact]
    public void Should_Throw_When_CompletingWithMissingSourceResults()
    {
        var run = NewRun();
        run.RecordSourceResult(SourceResult.Responded("fuente-a", "A", 1, Now));

        var error = Assert.Throws<DomainException>(() => run.Complete(2, Now));
        Assert.Equal("MISSING_SOURCE_RESULTS", error.Code);
    }

    [Fact]
    public void Should_Throw_When_SourceRecordedTwice()
    {
        var run = NewRun();
        run.RecordSourceResult(SourceResult.Responded("fuente-a", "A", 1, Now));

        Assert.Throws<DomainException>(() => run.RecordSourceResult(SourceResult.Responded("fuente-a", "A", 1, Now)));
    }

    [Fact]
    public void Should_RejectChanges_When_RunAlreadyFinished()
    {
        var run = NewRun();
        run.Fail("PATIENT_NOT_FOUND", Now);

        Assert.Equal(IntegrationRunStatus.Failed, run.Status);
        Assert.Equal("PATIENT_NOT_FOUND", run.FailureReason);
        Assert.Throws<DomainException>(() => run.Complete(0, Now));
    }

    [Fact]
    public void Should_RequireRequester_When_RunIsManual()
    {
        Assert.Throws<DomainException>(() => IntegrationRun.Start("ris-test", Guid.NewGuid(), IntegrationTrigger.Manual, null, "corr", Now));
        Assert.NotNull(IntegrationRun.Start("ris-test", Guid.NewGuid(), IntegrationTrigger.ConsentGranted, null, "corr", Now));
    }
}
