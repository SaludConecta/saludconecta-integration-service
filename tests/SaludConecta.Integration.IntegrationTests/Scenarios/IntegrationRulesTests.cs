using Hl7.Fhir.Model;
using SaludConecta.Integration.IntegrationTests.Infrastructure;

namespace SaludConecta.Integration.IntegrationTests.Scenarios;

/// <summary>clinical-integration.feature: @TS005 "Recurso no soportado", @TS006 "Identidad que no coincide", @TS008 versions.</summary>
public sealed class IntegrationRulesTests(IntegrationServiceFixture fixture) : IntegrationTestBase(fixture)
{
    private static readonly Guid Rosa = FakeExternalServices.RosaId;

    [Fact]
    public async System.Threading.Tasks.Task Should_SkipImmunizationWithoutInterrupting_When_SourceReturnsUnsupportedResource()
    {
        External.SourceA.AddToCompartmentSearch("Observation", "rosa", new Immunization
        {
            Id = "i-rosa-influenza",
            Status = Immunization.ImmunizationStatusCodes.Completed,
            Patient = new ResourceReference("Patient/rosa"),
            VaccineCode = new CodeableConcept("http://hl7.org/fhir/sid/cvx", "141", "Influenza")
        });

        var run = await RunAndWaitAsync(Rosa);

        Assert.Equal("COMPLETE", run.GetProperty("coverage").GetString());
        Assert.Equal(0L, await Fixture.ScalarAsync<long>("SELECT count(*) FROM integrated_resources WHERE fhir_id = 'i-rosa-influenza'"));
        Assert.True(await Fixture.ScalarAsync<long>("SELECT count(*) FROM integrated_resources WHERE source_id = 'fuente-a'") > 0);
    }

    [Fact]
    public async System.Threading.Tasks.Task Should_DiscardResourceAndNotAssociateIt_When_ItsPatientHasAnotherDni()
    {
        External.SourceA.AddToPatientSearch(new Patient { Id = "impostor", Identifier = [new Identifier("urn:pe:dni", "79999999")] });
        External.SourceA.AddToCompartmentSearch("Condition", "rosa", new Condition
        {
            Id = "c-impostor-asma",
            Subject = new ResourceReference("Patient/impostor"),
            Code = new CodeableConcept("http://hl7.org/fhir/sid/icd-10", "J45", "Asma")
        });

        await RunAndWaitAsync(Rosa);

        Assert.Equal(0L, await Fixture.ScalarAsync<long>("SELECT count(*) FROM integrated_resources WHERE fhir_id = 'c-impostor-asma'"));
        Assert.DoesNotContain(External.SourceA.Requests, request => request.Contains("Patient%2Fimpostor", StringComparison.Ordinal) || request.Contains("Patient/impostor", StringComparison.Ordinal));
        var resources = await IntegratedResourcesAsync(Rosa, "Condition");
        Assert.DoesNotContain(resources, resource => resource.GetProperty("sourceKey").GetProperty("fhirId").GetString() == "c-impostor-asma");
    }

    [Fact]
    public async System.Threading.Tasks.Task Should_NotCreateNewRecord_When_SourceDeliversSameVersionAgain()
    {
        await RunAndWaitAsync(Rosa);
        var countAfterFirstRun = await Fixture.ScalarAsync<long>("SELECT count(*) FROM integrated_resources");

        await RunAndWaitAsync(Rosa);

        Assert.Equal(countAfterFirstRun, await Fixture.ScalarAsync<long>("SELECT count(*) FROM integrated_resources"));
        Assert.Equal(1L, await Fixture.ScalarAsync<long>("SELECT count(*) FROM integrated_resources WHERE fhir_id = 'c-rosa-dm2' AND version_id = '1'"));
    }

    [Fact]
    public async System.Threading.Tasks.Task Should_MakeVersion3CurrentAndKeepVersion2AsHistory_When_SourceDeliversNewVersion()
    {
        var observation = External.SourceA.Get<Observation>("o-rosa-glu-2");
        External.SourceA.Put(observation, "2");
        await RunAndWaitAsync(Rosa);

        var updated = External.SourceA.Get<Observation>("o-rosa-glu-2");
        updated.Value = new Quantity(171, "mg/dL");
        External.SourceA.Put(updated, "3");
        await RunAndWaitAsync(Rosa);

        Assert.Equal("Superseded", await Fixture.ScalarAsync<string>("SELECT status FROM integrated_resources WHERE fhir_id = 'o-rosa-glu-2' AND version_id = '2'"));
        Assert.Equal("Current", await Fixture.ScalarAsync<string>("SELECT status FROM integrated_resources WHERE fhir_id = 'o-rosa-glu-2' AND version_id = '3'"));
        var observations = await IntegratedResourcesAsync(Rosa, "Observation");
        var current = Assert.Single(observations, resource => resource.GetProperty("sourceKey").GetProperty("fhirId").GetString() == "o-rosa-glu-2");
        Assert.Equal("3", current.GetProperty("sourceKey").GetProperty("versionId").GetString());
        Assert.Equal(171m, current.GetProperty("content").GetProperty("value").GetDecimal());
        await Fixture.Events.WaitForAsync("ResourcesIntegratedEvent", payload =>
            payload.GetProperty("changes").EnumerateArray().Any(change => change.GetProperty("change").GetString() == "UPDATED"));
    }
}
