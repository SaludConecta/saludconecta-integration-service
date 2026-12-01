using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using SaludConecta.Integration.IntegrationTests.Infrastructure;

namespace SaludConecta.Integration.IntegrationTests.Scenarios;

/// <summary>clinical-integration.feature: @TS022 "Copia alterada en el ODS", @TS023 documents.</summary>
public sealed class InternalResourcesAndDocumentsTests(IntegrationServiceFixture fixture) : IntegrationTestBase(fixture)
{
    private static readonly Guid Rosa = FakeExternalServices.RosaId;

    [Fact]
    public async Task Should_ServeNormalizedResourcesWithProvenanceAndHash_When_ServiceRequestsThem()
    {
        await RunAndWaitAsync(Rosa);

        var allergies = await IntegratedResourcesAsync(Rosa, "AllergyIntolerance");

        var penicillin = Assert.Single(allergies);
        Assert.Equal("AllergyIntolerance", penicillin.GetProperty("resourceType").GetString());
        Assert.Equal("Penicilina", penicillin.GetProperty("content").GetProperty("substance").GetString());
        var provenance = penicillin.GetProperty("provenance");
        Assert.Equal("fuente-a", provenance.GetProperty("sourceId").GetString());
        Assert.Equal("C.S. Santa Rosa", provenance.GetProperty("establishmentName").GetString());
        Assert.Equal("Luis Mendoza", provenance.GetProperty("author").GetString());
        Assert.Equal("UNKNOWN", provenance.GetProperty("validationStatus").GetString());
        Assert.Matches("^[0-9a-f]{64}$", penicillin.GetProperty("contentHash").GetString());
    }

    [Fact]
    public async Task Should_ExcludePublishDiscrepancyAndAskSourceAgain_When_ContentWasModifiedInDatabase()
    {
        await RunAndWaitAsync(Rosa);
        var resourceId = await Fixture.ScalarAsync<Guid>("SELECT id FROM integrated_resources WHERE fhir_id = 'c-rosa-dm2'");
        await Fixture.ExecuteAsync(
            "UPDATE integrated_resources SET content = jsonb_set(content, '{description}', '\"Diabetes mellitus tipo 1\"') WHERE id = @id",
            ("id", resourceId));
        External.SourceA.Requests.Clear();

        var conditions = await IntegratedResourcesAsync(Rosa, "Condition");

        Assert.DoesNotContain(conditions, resource => resource.GetProperty("resourceId").GetGuid() == resourceId);
        var discrepancy = await Fixture.Events.WaitForAsync("IntegrityDiscrepancyDetectedEvent", payload => payload.GetProperty("resourceId").GetGuid() == resourceId);
        Assert.Equal("Condition", discrepancy.Payload.GetProperty("resourceType").GetString());
        Assert.Equal(Rosa, discrepancy.Payload.GetProperty("patientId").GetGuid());

        // The source is asked again and the copy is restored.
        var restored = await WaitUntilAsync(async () =>
            (await IntegratedResourcesAsync(Rosa, "Condition")).Any(resource => resource.GetProperty("resourceId").GetGuid() == resourceId));
        Assert.True(restored);
        Assert.Contains(External.SourceA.Requests, request => request.EndsWith("/fhir/Condition/c-rosa-dm2", StringComparison.Ordinal));
        var repaired = (await IntegratedResourcesAsync(Rosa, "Condition")).Single(resource => resource.GetProperty("resourceId").GetGuid() == resourceId);
        Assert.Equal("Diabetes mellitus tipo 2", repaired.GetProperty("content").GetProperty("description").GetString());
    }

    [Fact]
    public async Task Should_IntegrateAndLinkReferralAndCounterReferral_When_TheyComeFromDifferentSources()
    {
        await RunAndWaitAsync(Rosa);

        var documents = await IntegratedResourcesAsync(Rosa, "DocumentReference");
        var referral = documents.Single(document => document.GetProperty("content").GetProperty("documentKey").GetString() == "REF-2026-0001");
        var counterReferral = documents.Single(document => document.GetProperty("content").GetProperty("documentKey").GetString() == "CREF-2026-0001");
        Assert.Equal("fuente-a", referral.GetProperty("sourceKey").GetProperty("sourceId").GetString());
        Assert.Equal("fuente-b", counterReferral.GetProperty("sourceKey").GetProperty("sourceId").GetString());
        Assert.Equal("REF-2026-0001", counterReferral.GetProperty("content").GetProperty("relatesToFhirId").GetString());

        var linked = await Fixture.Events.WaitForAsync("DocumentsLinkedEvent");
        Assert.Equal(referral.GetProperty("resourceId").GetGuid(), linked.Payload.GetProperty("referenceDocumentId").GetGuid());
        Assert.Equal(counterReferral.GetProperty("resourceId").GetGuid(), linked.Payload.GetProperty("counterReferenceDocumentId").GetGuid());
        Assert.Equal(referral.GetProperty("resourceId").GetGuid(),
            await Fixture.ScalarAsync<Guid>("SELECT linked_reference_document_id FROM document_contents WHERE document_key = 'CREF-2026-0001'"));
    }

    [Fact]
    public async Task Should_ServeStoredPdf_When_DocumentWasPreloaded()
    {
        await RunAndWaitAsync(Rosa);
        var documentId = await Fixture.ScalarAsync<Guid>("SELECT document_id FROM document_contents WHERE document_key = 'EPI-2026-0001'");
        Assert.Equal("Stored", await Fixture.ScalarAsync<string>("SELECT status FROM document_contents WHERE document_id = @id", ("id", documentId)));
        Assert.StartsWith("s3://clinical-documents/", await Fixture.ScalarAsync<string>("SELECT storage_location FROM document_contents WHERE document_id = @id", ("id", documentId)));
        External.SourceB.IsDown = true;
        using var client = Service();

        var response = await client.GetAsync($"/internal/v1/documents/{documentId}/content");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/pdf", response.Content.Headers.ContentType?.MediaType);
        Assert.StartsWith("%PDF", System.Text.Encoding.ASCII.GetString(await response.Content.ReadAsByteArrayAsync(), 0, 4));
    }

    [Fact]
    public async Task Should_ReportDocumentNotAvailable_When_ContentIsNotCachedAndSourceDoesNotRespond()
    {
        await RunAndWaitAsync(Rosa);
        var documentId = await Fixture.ScalarAsync<Guid>("SELECT document_id FROM document_contents WHERE document_key = 'EPI-2026-0001'");
        await Fixture.ExecuteAsync(
            "UPDATE document_contents SET status = 'Pending', storage_location = NULL, content_hash = NULL, size_bytes = NULL WHERE document_id = @id",
            ("id", documentId));
        External.SourceB.IsDown = true;
        using var client = Service();

        var response = await client.GetAsync($"/internal/v1/documents/{documentId}/content");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Información no disponible", problem.GetProperty("title").GetString());
        Assert.Equal("Unavailable", await Fixture.ScalarAsync<string>("SELECT status FROM document_contents WHERE document_id = @id", ("id", documentId)));
    }

    [Fact]
    public async Task Should_FetchFromSourceAndCache_When_ContentIsNotCachedButSourceResponds()
    {
        await RunAndWaitAsync(Rosa);
        var documentId = await Fixture.ScalarAsync<Guid>("SELECT document_id FROM document_contents WHERE document_key = 'REF-2026-0001'");
        await Fixture.ExecuteAsync(
            "UPDATE document_contents SET status = 'Pending', storage_location = NULL, content_hash = NULL, size_bytes = NULL WHERE document_id = @id",
            ("id", documentId));
        using var client = Service();

        var response = await client.GetAsync($"/internal/v1/documents/{documentId}/content");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains(External.SourceA.Requests, request => request.EndsWith("/fhir/DocumentReference/d-rosa-ref-1", StringComparison.Ordinal));
        Assert.Equal("Stored", await Fixture.ScalarAsync<string>("SELECT status FROM document_contents WHERE document_id = @id", ("id", documentId)));
    }

    [Fact]
    public async Task Should_Return404_When_DocumentDoesNotExist()
    {
        using var client = Service();

        var response = await client.GetAsync($"/internal/v1/documents/{Guid.NewGuid()}/content");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Should_RejectInternalEndpoints_When_CallerIsNotAService()
    {
        using var anonymous = Fixture.CreateClient();
        using var professional = Professional();

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync($"/internal/v1/patients/{Rosa}/integrated-resources")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await professional.GetAsync($"/internal/v1/patients/{Rosa}/integrated-resources")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await professional.GetAsync($"/internal/v1/documents/{Guid.NewGuid()}/content")).StatusCode);
    }

    [Fact]
    public async Task Should_Return400_When_TypeIsNotSupported()
    {
        using var client = Service();

        var response = await client.GetAsync($"/internal/v1/patients/{Rosa}/integrated-resources?type=Immunization");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    private static async Task<bool> WaitUntilAsync(Func<Task<bool>> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (DateTime.UtcNow < deadline)
        {
            if (await condition())
            {
                return true;
            }

            await Task.Delay(250);
        }

        return false;
    }
}
