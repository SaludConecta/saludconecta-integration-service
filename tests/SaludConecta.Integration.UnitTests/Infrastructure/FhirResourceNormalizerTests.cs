using System.Text.Json.Nodes;
using Hl7.Fhir.Model;
using SaludConecta.Integration.Domain.Documents;
using SaludConecta.Integration.Domain.Resources;
using SaludConecta.Integration.Infrastructure.Fhir;
using SaludConecta.Integration.UnitTests.Fakes;

namespace SaludConecta.Integration.UnitTests.Infrastructure;

public sealed class FhirResourceNormalizerTests
{
    private static readonly IReadOnlyList<Resource> SourceA = SeedData.LoadBundle("fuente-a");
    private static readonly IReadOnlyList<Resource> SourceB = SeedData.LoadBundle("fuente-b");

    private static string? ResolveName(string reference) => reference switch
    {
        "Practitioner/dr-mendoza" => "Luis Mendoza",
        "Practitioner/dra-salas" => "Ana Salas",
        "Practitioner/dr-vega" => "Martín Vega",
        _ => null
    };

    private static (JsonObject Content, SaludConecta.Integration.Application.Ports.NormalizedResource Normalized) Normalize(IReadOnlyList<Resource> bundle, string id, bool sourceB = false)
    {
        var resource = bundle.Single(candidate => candidate.Id == id);
        var normalized = FhirResourceNormalizer.Normalize(resource, sourceB ? SeedData.SourceB : SeedData.SourceA, ResolveName)!;
        return (JsonNode.Parse(normalized.ContentJson)!.AsObject(), normalized);
    }

    [Fact]
    public void Should_MapAllergyFields_When_NormalizingAllergyIntolerance()
    {
        var (content, normalized) = Normalize(SourceA, "a-rosa-penicilina");

        Assert.Equal(ClinicalResourceType.AllergyIntolerance, normalized.ResourceType);
        Assert.Equal("Penicilina", (string?)content["substance"]);
        Assert.Equal("penicillin", (string?)content["code"]);
        Assert.Equal("urn:saludconecta:substance", (string?)content["system"]);
        Assert.Equal("high", (string?)content["criticality"]);
        Assert.Equal("Urticaria", (string?)content["reaction"]);
        Assert.Equal("active", (string?)content["clinicalStatus"]);
        Assert.Equal("2025-02-10", (string?)content["recordedAt"]);
        Assert.Equal("Luis Mendoza", normalized.Provenance.Author);
        Assert.Equal("C.S. Santa Rosa", normalized.Provenance.EstablishmentName);
        Assert.Equal(SeedData.SourceA.EstablishmentId, normalized.Provenance.EstablishmentId);
    }

    [Fact]
    public void Should_LeaveMissingFieldsNull_When_SourceDoesNotProvideThem()
    {
        var (content, normalized) = Normalize(SourceA, "c-rosa-dm2");

        Assert.True(content.ContainsKey("onsetDate"));
        Assert.Equal("2019-05-20", (string?)content["onsetDate"]);
        Assert.Equal(ValidationStatus.Unknown, normalized.Provenance.ValidationStatus);
        Assert.Null(normalized.Provenance.RecordedAt);
    }

    [Fact]
    public void Should_ExtractSubstanceIngredients_When_MedicationHasSubstanceCoding()
    {
        var (content, _) = Normalize(SourceB, "m-rosa-amoxicilina", sourceB: true);

        Assert.Equal("Amoxicilina 500 mg", (string?)content["name"]);
        Assert.Equal("amoxicillin-500", (string?)content["code"]);
        Assert.Equal("2026-11-25", (string?)content["effectiveFrom"]);
        Assert.Equal(["penicillin"], content["ingredientCodes"]!.AsArray().Select(node => (string?)node));
    }

    [Fact]
    public void Should_MapCriticalInterpretation_When_ObservationIsHH()
    {
        var (content, normalized) = Normalize(SourceB, "o-rosa-glu-4", sourceB: true);

        Assert.Equal("2345-7", (string?)content["code"]);
        Assert.Equal(420m, (decimal?)content["value"]);
        Assert.Equal("mg/dL", (string?)content["unit"]);
        Assert.Equal(70m, (decimal?)content["referenceLow"]);
        Assert.Equal(100m, (decimal?)content["referenceHigh"]);
        Assert.Equal("CRITICAL", (string?)content["interpretation"]);
        Assert.Null(content["valueText"]);
        Assert.Equal(ValidationStatus.Validated, normalized.Provenance.ValidationStatus);
    }

    [Fact]
    public void Should_MapEncounterClass_When_NormalizingEncounter()
    {
        var (content, _) = Normalize(SourceA, "e-rosa-1");

        Assert.Equal("OUTPATIENT", (string?)content["type"]);
        Assert.Equal("Control de diabetes", (string?)content["reason"]);
        Assert.Equal("Luis Mendoza", (string?)content["practitioner"]);
        Assert.Equal(SeedData.SourceA.EstablishmentId.ToString(), (string?)content["establishmentId"]);
    }

    [Fact]
    public void Should_KeepDocumentKeysAndInlineContent_When_NormalizingCounterReferral()
    {
        var (content, normalized) = Normalize(SourceB, "d-rosa-contra-1", sourceB: true);

        Assert.Equal("CREF-2026-0001", (string?)content["documentKey"]);
        Assert.Equal("COUNTER_REFERRAL", (string?)content["docType"]);
        Assert.Equal("REF-2026-0001", (string?)content["relatesToFhirId"]);
        Assert.Equal("application/pdf", (string?)content["contentType"]);
        Assert.Null(content["attachmentUrl"]);
        Assert.Equal(ClinicalDocumentType.CounterReferral, normalized.Document!.DocumentType);
        Assert.Equal("REF-2026-0001", normalized.Document.RelatesToDocumentKey);
        Assert.StartsWith("%PDF", System.Text.Encoding.ASCII.GetString(normalized.Document.InlineData!, 0, 4));
    }

    [Theory]
    [InlineData("d-rosa-ref-1", false)]
    [InlineData("d-rosa-contra-1", true)]
    [InlineData("d-rosa-epi-1", true)]
    public void Should_MarkContentAvailable_When_AttachmentHasInlineData(string id, bool sourceB)
    {
        var (content, _) = Normalize(sourceB ? SourceB : SourceA, id, sourceB);

        Assert.Null(content["attachmentUrl"]);
        Assert.True((bool?)content["contentAvailable"]);
    }

    [Theory]
    [InlineData("https://fuente-a.test/Binary/doc-1", true)]
    [InlineData(null, false)]
    public void Should_MarkContentAvailable_When_AttachmentHasUrl(string? url, bool expected)
    {
        var document = new DocumentReference
        {
            Id = "d-url-1",
            Subject = new ResourceReference("Patient/rosa"),
            Content = [new DocumentReference.ContentComponent { Attachment = new Attachment { ContentType = "application/pdf", Url = url } }]
        };

        var normalized = FhirResourceNormalizer.Normalize(document, SeedData.SourceA, ResolveName)!;
        var content = JsonNode.Parse(normalized.ContentJson)!.AsObject();

        Assert.Equal(expected, (bool?)content["contentAvailable"]);
    }

    [Theory]
    [InlineData("d-rosa-ref-1", false, "REFERRAL")]
    [InlineData("d-rosa-epi-1", true, "DISCHARGE_SUMMARY")]
    public void Should_MapDocumentType_When_TypeIsLoinc(string id, bool sourceB, string expected)
    {
        var (content, _) = Normalize(sourceB ? SourceB : SourceA, id, sourceB);

        Assert.Equal(expected, (string?)content["docType"]);
    }

    [Fact]
    public void Should_ReturnNull_When_ResourceTypeIsOutsideMvpScope()
    {
        var immunization = new Immunization { Id = "i-1", Patient = new ResourceReference("Patient/rosa") };

        Assert.Null(FhirResourceNormalizer.Normalize(immunization, SeedData.SourceA, ResolveName));
    }

    [Theory]
    [InlineData("Patient/rosa", "rosa")]
    [InlineData("http://fuente-a.test/fhir/Patient/rosa/_history/2", "rosa")]
    [InlineData("Practitioner/dr-mendoza", null)]
    public void Should_ExtractPatientId_When_ReferenceIsRelativeOrAbsolute(string reference, string? expected)
    {
        Assert.Equal(expected, FhirResourceNormalizer.ReferencedId(reference, "Patient"));
    }

    [Fact]
    public void Should_NeverIncludeRawFhir_When_Normalizing()
    {
        var (content, _) = Normalize(SourceA, "o-rosa-glu-1");

        Assert.False(content.ContainsKey("resourceType"));
        Assert.False(content.ContainsKey("subject"));
    }
}
