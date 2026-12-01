using Hl7.Fhir.Model;
using SaludConecta.Integration.Application.Events;
using SaludConecta.Integration.Application.Ports;
using SaludConecta.Integration.Domain.Documents;
using SaludConecta.Integration.Domain.Patients;
using SaludConecta.Integration.Domain.Resources;
using SaludConecta.Integration.Domain.Runs;
using SaludConecta.Integration.UnitTests.Fakes;

namespace SaludConecta.Integration.UnitTests.Application;

public sealed class ExecuteIntegrationRunCommandHandlerTests
{
    private readonly ApplicationHarness _harness = new();

    [Fact]
    public async System.Threading.Tasks.Task Should_CompleteWithCompleteCoverageAndPublishResourcesIntegrated_When_BothSourcesRespond()
    {
        _harness.BothSourcesRespondForRosa();

        var run = await _harness.RunForRosaAsync();

        Assert.Equal(IntegrationRunStatus.Completed, run.Status);
        Assert.Equal(CoverageStatus.Complete, run.Coverage);
        Assert.All(run.SourceResults, result => Assert.Equal(SourceStatus.Responded, result.Status));
        var integrated = Assert.Single(_harness.Outbox.OfType<ResourcesIntegratedPayload>());
        Assert.Equal("COMPLETE", integrated.Coverage);
        Assert.Equal(run.Id, integrated.RunId);
        Assert.Equal(_harness.Store.Resources.Count, integrated.Changes.Count);
        Assert.All(integrated.Changes, change => Assert.Equal("CREATED", change.Change));
        Assert.Contains(_harness.Store.Resources, resource => resource.SourceKey.SourceId == "fuente-a");
        Assert.Contains(_harness.Store.Resources, resource => resource.SourceKey.SourceId == "fuente-b");
        Assert.Equal("corr-run", _harness.Outbox.Events.Single(recorded => recorded.EventType == IntegrationEventTypes.ResourcesIntegrated).CorrelationId);
    }

    [Fact]
    public async System.Threading.Tasks.Task Should_KeepSourceAResultsAndMarkPartial_When_SourceBDoesNotRespond()
    {
        _harness.Gateway.Records["fuente-a"] = SeedData.RecordFor(SeedData.SourceA, "rosa");
        _harness.Gateway.Records["fuente-b"] = SourceFetchResult.Failed(SourceFetchStatus.Unavailable, "TIMEOUT");

        var run = await _harness.RunForRosaAsync();

        Assert.Equal(CoverageStatus.Partial, run.Coverage);
        Assert.Contains(run.SourceResults, result => result is { SourceId: "fuente-b", Status: SourceStatus.Unavailable, ErrorCode: "TIMEOUT", ResourceCount: 0 });
        Assert.All(_harness.Store.Resources, resource => Assert.Equal("fuente-a", resource.SourceKey.SourceId));
        Assert.NotEmpty(_harness.Store.Resources);
        var unavailable = Assert.Single(_harness.Outbox.OfType<SourceUnavailablePayload>());
        Assert.Equal("fuente-b", unavailable.SourceId);
        Assert.Equal("PARTIAL", Assert.Single(_harness.Outbox.OfType<ResourcesIntegratedPayload>()).Coverage);
    }

    [Fact]
    public async System.Threading.Tasks.Task Should_SkipResourceWithoutInterrupting_When_SourceReturnsUnsupportedType()
    {
        var record = SeedData.RecordFor(SeedData.SourceA, "rosa");
        var immunization = new Immunization { Id = "i-rosa-1", Patient = new ResourceReference("Patient/rosa") };
        _harness.Gateway.Records["fuente-a"] = record with { Resources = [.. record.Resources, SeedData.ToSourceResource(immunization, SeedData.SourceA, null, "1")] };
        _harness.Gateway.Records["fuente-b"] = SeedData.RecordFor(SeedData.SourceB, "rosa");

        var run = await _harness.RunForRosaAsync();

        Assert.Equal(CoverageStatus.Complete, run.Coverage);
        Assert.DoesNotContain(_harness.Store.Resources, resource => resource.SourceKey.FhirId == "i-rosa-1");
        Assert.Equal(record.Resources.Count, run.SourceResults.Single(result => result.SourceId == "fuente-a").ResourceCount);
    }

    [Fact]
    public async System.Threading.Tasks.Task Should_DiscardResource_When_ItsPatientHasAnotherDni()
    {
        var record = SeedData.RecordFor(SeedData.SourceA, "rosa");
        var impostor = new SourcePatient("impostor", [new PatientIdentifier(PatientIdentity.DniSystem, "79999999")]);
        var foreignCondition = new Condition
        {
            Id = "c-impostor",
            Subject = new ResourceReference("Patient/impostor"),
            Code = new CodeableConcept("http://hl7.org/fhir/sid/icd-10", "J45", "Asma")
        };
        _harness.Gateway.Records["fuente-a"] = record with
        {
            Patients = [.. record.Patients, impostor],
            Resources = [.. record.Resources, SeedData.ToSourceResource(foreignCondition, SeedData.SourceA, null, "1")]
        };
        _harness.Gateway.Records["fuente-b"] = SeedData.RecordFor(SeedData.SourceB, "rosa");

        await _harness.RunForRosaAsync();

        Assert.DoesNotContain(_harness.Store.Resources, resource => resource.SourceKey.FhirId == "c-impostor");
        Assert.All(_harness.Store.Resources, resource => Assert.Equal(SeedData.RosaId, resource.PatientId));
    }

    [Fact]
    public async System.Threading.Tasks.Task Should_NotCreateNewRecord_When_SameVersionIsDeliveredAgain()
    {
        _harness.BothSourcesRespondForRosa();
        await _harness.RunForRosaAsync();
        var countAfterFirstRun = _harness.Store.Resources.Count;

        await _harness.RunForRosaAsync(IntegrationTrigger.Scheduled);

        Assert.Equal(countAfterFirstRun, _harness.Store.Resources.Count);
        Assert.Empty(_harness.Outbox.OfType<ResourcesIntegratedPayload>().Last().Changes);
    }

    [Fact]
    public async System.Threading.Tasks.Task Should_ReplaceCurrentAndKeepPreviousAsHistory_When_NewVersionArrives()
    {
        _harness.BothSourcesRespondForRosa();
        await _harness.RunForRosaAsync();
        var original = _harness.Store.Resources.Single(resource => resource.SourceKey.FhirId == "o-rosa-glu-1");

        var updated = (Observation)SeedData.LoadBundle("fuente-a").Single(resource => resource.Id == "o-rosa-glu-1");
        updated.Value = new Quantity(190, "mg/dL");
        var record = SeedData.RecordFor(SeedData.SourceA, "rosa", resource => resource.Id != "o-rosa-glu-1");
        _harness.Gateway.Records["fuente-a"] = record with { Resources = [.. record.Resources, SeedData.ToSourceResource(updated, SeedData.SourceA, null, "2")] };

        await _harness.RunForRosaAsync(IntegrationTrigger.Scheduled);

        var versions = _harness.Store.Resources.Where(resource => resource.SourceKey.FhirId == "o-rosa-glu-1").ToList();
        Assert.Equal(2, versions.Count);
        Assert.Equal(ResourceIntegrationStatus.Superseded, original.Status);
        var current = versions.Single(resource => resource.Status == ResourceIntegrationStatus.Current);
        Assert.Equal("2", current.SourceKey.VersionId);
        Assert.Contains("\"value\":190", current.Content);
        var change = Assert.Single(_harness.Outbox.OfType<ResourcesIntegratedPayload>().Last().Changes);
        Assert.Equal(new ResourceChange(current.Id, "Observation", "UPDATED"), change);
    }

    [Fact]
    public async System.Threading.Tasks.Task Should_LinkDocumentsAcrossSourcesAndPublishEvent_When_CounterReferralRelatesToReferral()
    {
        _harness.BothSourcesRespondForRosa();

        await _harness.RunForRosaAsync();

        var referral = _harness.Store.Documents.Single(document => document.DocumentKey == "REF-2026-0001");
        var counterReferral = _harness.Store.Documents.Single(document => document.DocumentKey == "CREF-2026-0001");
        Assert.Equal("fuente-a", referral.SourceId);
        Assert.Equal("fuente-b", counterReferral.SourceId);
        Assert.Equal(referral.DocumentId, counterReferral.LinkedReferenceDocumentId);
        var linked = Assert.Single(_harness.Outbox.OfType<DocumentsLinkedPayload>());
        Assert.Equal(new DocumentsLinkedPayload(SeedData.RosaId, referral.DocumentId, counterReferral.DocumentId), linked);
        Assert.All(_harness.Store.Documents, document => Assert.Equal(DocumentContentStatus.Stored, document.Status));
    }

    [Fact]
    public async System.Threading.Tasks.Task Should_LinkStoredCounterReferral_When_ReferralArrivesInLaterRun()
    {
        _harness.Gateway.Records["fuente-a"] = SourceFetchResult.Failed(SourceFetchStatus.Unavailable, "TIMEOUT");
        _harness.Gateway.Records["fuente-b"] = SeedData.RecordFor(SeedData.SourceB, "rosa");
        await _harness.RunForRosaAsync();
        Assert.Empty(_harness.Outbox.OfType<DocumentsLinkedPayload>());

        _harness.BothSourcesRespondForRosa();
        await _harness.RunForRosaAsync(IntegrationTrigger.Scheduled);

        var linked = Assert.Single(_harness.Outbox.OfType<DocumentsLinkedPayload>());
        var referral = _harness.Store.Documents.Single(document => document.DocumentKey == "REF-2026-0001");
        Assert.Equal(referral.DocumentId, linked.ReferenceDocumentId);
    }

    [Fact]
    public async System.Threading.Tasks.Task Should_FailWithoutReadingSources_When_PatientIsUnknownToIam()
    {
        _harness.Identities.Identities.Clear();
        _harness.BothSourcesRespondForRosa();

        var run = await _harness.RunForRosaAsync();

        Assert.Equal(IntegrationRunStatus.Failed, run.Status);
        Assert.Equal("PATIENT_NOT_FOUND", run.FailureReason);
        Assert.Equal(CoverageStatus.None, run.Coverage);
        Assert.Empty(_harness.Gateway.Calls);
        Assert.Empty(_harness.Outbox.Events);
    }

    [Fact]
    public async System.Threading.Tasks.Task Should_HaveNoCoverage_When_NoSourceResponds()
    {
        var run = await _harness.RunForRosaAsync();

        Assert.Equal(IntegrationRunStatus.Completed, run.Status);
        Assert.Equal(CoverageStatus.None, run.Coverage);
        Assert.Equal(2, _harness.Outbox.OfType<SourceUnavailablePayload>().Count());
    }
}
