using System.Globalization;
using System.Text.Json.Nodes;
using Hl7.Fhir.Model;
using SaludConecta.Integration.Application.Ports;
using SaludConecta.Integration.Domain.Documents;
using SaludConecta.Integration.Domain.Resources;
using SaludConecta.Integration.Domain.Sources;
using Provenance = SaludConecta.Integration.Domain.Resources.Provenance;

namespace SaludConecta.Integration.Infrastructure.Fhir;

/// <summary>
/// Translates FHIR R4 resources into the normalized representation of docs/normalized-resources.md.
/// Missing fields are null: no default value is ever invented.
/// </summary>
public static class FhirResourceNormalizer
{
    public const string SubstanceSystem = "urn:saludconecta:substance";
    public const string LoincSystem = "http://loinc.org";
    public const string DocumentTypeSystem = "urn:saludconecta:doc-type";

    /// <summary>Resolves the display name of a referenced Practitioner or Organization ("Practitioner/x").</summary>
    public delegate string? ReferenceNameResolver(string reference);

    /// <summary>Returns null for resource types outside the MVP scope (they are skipped).</summary>
    public static NormalizedResource? Normalize(Resource resource, ClinicalSource source, ReferenceNameResolver resolveName) =>
        resource switch
        {
            AllergyIntolerance allergy => NormalizeAllergy(allergy, source, resolveName),
            Condition condition => NormalizeCondition(condition, source, resolveName),
            MedicationStatement medication => NormalizeMedication(medication, source, resolveName),
            Observation observation => NormalizeObservation(observation, source, resolveName),
            Encounter encounter => NormalizeEncounter(encounter, source, resolveName),
            DocumentReference document => NormalizeDocument(document, source, resolveName),
            _ => null
        };

    /// <summary>FHIR id of the patient the resource belongs to (<c>patient</c> or <c>subject</c>).</summary>
    public static string? PatientFhirId(Resource resource)
    {
        var reference = resource switch
        {
            AllergyIntolerance allergy => allergy.Patient,
            Condition condition => condition.Subject,
            MedicationStatement medication => medication.Subject,
            Observation observation => observation.Subject,
            Encounter encounter => encounter.Subject,
            DocumentReference document => document.Subject,
            _ => null
        };
        return ReferencedId(reference?.Reference, "Patient");
    }

    public static string? ReferencedId(string? reference, string resourceType)
    {
        if (string.IsNullOrWhiteSpace(reference))
        {
            return null;
        }

        var marker = resourceType + "/";
        var index = reference.LastIndexOf(marker, StringComparison.Ordinal);
        if (index < 0)
        {
            return null;
        }

        var id = reference[(index + marker.Length)..];
        var historyIndex = id.IndexOf('/', StringComparison.Ordinal);
        return historyIndex < 0 ? id : id[..historyIndex];
    }

    private static NormalizedResource NormalizeAllergy(AllergyIntolerance allergy, ClinicalSource source, ReferenceNameResolver resolveName)
    {
        var coding = allergy.Code?.Coding.FirstOrDefault(candidate => candidate.System == SubstanceSystem) ?? allergy.Code?.Coding.FirstOrDefault();
        var content = new JsonObject
        {
            ["substance"] = Text(allergy.Code),
            ["code"] = coding?.Code,
            ["system"] = coding?.System,
            ["criticality"] = Literal(allergy.CriticalityElement),
            ["reaction"] = allergy.Reaction.FirstOrDefault()?.Manifestation.FirstOrDefault()?.Text,
            ["clinicalStatus"] = allergy.ClinicalStatus?.Coding.FirstOrDefault()?.Code,
            ["recordedAt"] = allergy.RecordedDate
        };
        var author = Name(allergy.Recorder, resolveName) ?? Name(allergy.Asserter, resolveName);
        return Build(ClinicalResourceType.AllergyIntolerance, content, allergy, source, author, VerificationStatus(allergy.VerificationStatus));
    }

    private static NormalizedResource NormalizeCondition(Condition condition, ClinicalSource source, ReferenceNameResolver resolveName)
    {
        var coding = condition.Code?.Coding.FirstOrDefault();
        var content = new JsonObject
        {
            ["description"] = Text(condition.Code),
            ["code"] = coding?.Code,
            ["system"] = coding?.System,
            ["clinicalStatus"] = condition.ClinicalStatus?.Coding.FirstOrDefault()?.Code,
            ["onsetDate"] = (condition.Onset as FhirDateTime)?.Value,
            ["recordedAt"] = condition.RecordedDate
        };
        var author = Name(condition.Recorder, resolveName) ?? Name(condition.Asserter, resolveName);
        return Build(ClinicalResourceType.Condition, content, condition, source, author, VerificationStatus(condition.VerificationStatus));
    }

    private static NormalizedResource NormalizeMedication(MedicationStatement medication, ClinicalSource source, ReferenceNameResolver resolveName)
    {
        var concept = medication.Medication as CodeableConcept;
        var coding = concept?.Coding.FirstOrDefault();
        var effectiveFrom = medication.Effective switch
        {
            Period period => period.Start,
            FhirDateTime dateTime => dateTime.Value,
            _ => null
        };
        var ingredientCodes = new JsonArray(concept?.Coding
            .Where(candidate => candidate.System == SubstanceSystem && candidate.Code is not null)
            .Select(candidate => (JsonNode?)JsonValue.Create(candidate.Code))
            .ToArray() ?? []);
        var content = new JsonObject
        {
            ["name"] = Text(concept),
            ["code"] = coding?.Code,
            ["system"] = coding?.System,
            ["dosage"] = medication.Dosage.FirstOrDefault()?.Text,
            ["status"] = Literal(medication.StatusElement),
            ["effectiveFrom"] = effectiveFrom,
            ["ingredientCodes"] = ingredientCodes
        };
        var author = Name(medication.InformationSource, resolveName);
        return Build(ClinicalResourceType.MedicationStatement, content, medication, source, author, ValidationStatus.Unknown);
    }

    private static NormalizedResource NormalizeObservation(Observation observation, ClinicalSource source, ReferenceNameResolver resolveName)
    {
        var coding = observation.Code?.Coding.FirstOrDefault();
        var quantity = observation.Value as Quantity;
        var range = observation.ReferenceRange.FirstOrDefault();
        var content = new JsonObject
        {
            ["code"] = coding?.Code,
            ["system"] = coding?.System,
            ["display"] = coding?.Display ?? observation.Code?.Text,
            ["value"] = quantity?.Value,
            ["valueText"] = (observation.Value as FhirString)?.Value,
            ["unit"] = quantity?.Unit,
            ["referenceLow"] = range?.Low?.Value,
            ["referenceHigh"] = range?.High?.Value,
            ["interpretation"] = Interpretation(observation.Interpretation.FirstOrDefault()?.Coding.FirstOrDefault()?.Code),
            ["effectiveAt"] = (observation.Effective as FhirDateTime)?.Value
        };
        var author = Name(observation.Performer.FirstOrDefault(), resolveName);
        var status = Literal(observation.StatusElement) switch
        {
            "final" or "amended" or "corrected" => ValidationStatus.Validated,
            "preliminary" or "registered" => ValidationStatus.NotValidated,
            _ => ValidationStatus.Unknown
        };
        return Build(ClinicalResourceType.Observation, content, observation, source, author, status);
    }

    private static NormalizedResource NormalizeEncounter(Encounter encounter, ClinicalSource source, ReferenceNameResolver resolveName)
    {
        var practitioner = Name(encounter.Participant.FirstOrDefault()?.Individual, resolveName);
        var content = new JsonObject
        {
            ["date"] = encounter.Period?.Start,
            ["type"] = encounter.Class?.Code switch
            {
                "AMB" => "OUTPATIENT",
                "EMER" => "EMERGENCY",
                "IMP" => "INPATIENT",
                _ => null
            },
            ["reason"] = encounter.ReasonCode.FirstOrDefault()?.Text,
            ["practitioner"] = practitioner,
            ["establishmentId"] = EstablishmentOf(encounter.ServiceProvider, source)
        };
        return Build(ClinicalResourceType.Encounter, content, encounter, source, practitioner, ValidationStatus.Unknown);
    }

    private static NormalizedResource NormalizeDocument(DocumentReference document, ClinicalSource source, ReferenceNameResolver resolveName)
    {
        var attachment = document.Content.FirstOrDefault()?.Attachment;
        var documentType = DocumentTypeOf(document.Type);
        var relatesTo = document.RelatesTo.FirstOrDefault()?.Target?.Identifier?.Value;
        var content = new JsonObject
        {
            ["documentKey"] = document.MasterIdentifier?.Value,
            ["docType"] = documentType switch
            {
                ClinicalDocumentType.DischargeSummary => "DISCHARGE_SUMMARY",
                ClinicalDocumentType.Referral => "REFERRAL",
                ClinicalDocumentType.CounterReferral => "COUNTER_REFERRAL",
                _ => null
            },
            ["title"] = document.Description,
            ["date"] = document.DateElement?.Value?.ToString("yyyy-MM-ddTHH:mm:sszzz", CultureInfo.InvariantCulture),
            ["contentType"] = attachment?.ContentType,
            ["attachmentUrl"] = attachment?.Url,
            // Content can be read when the source embeds it (data) or points to it (url).
            ["contentAvailable"] = attachment?.Data is { Length: > 0 } || !string.IsNullOrWhiteSpace(attachment?.Url),
            ["relatesToFhirId"] = relatesTo,
            ["originEstablishmentId"] = EstablishmentOf(document.Custodian, source),
            ["destinationEstablishmentId"] = document.Context?.Related.FirstOrDefault()?.Identifier?.Value,
            ["reason"] = document.Description
        };
        var author = Name(document.Author.FirstOrDefault(), resolveName);
        var status = Literal(document.DocStatusElement) switch
        {
            "final" or "amended" => ValidationStatus.Validated,
            "preliminary" => ValidationStatus.NotValidated,
            _ => ValidationStatus.Unknown
        };
        var normalizedDocument = new NormalizedDocument(document.MasterIdentifier?.Value, relatesTo, documentType,
            attachment?.ContentType, attachment?.Url, attachment?.Data);
        return Build(ClinicalResourceType.DocumentReference, content, document, source, author, status, normalizedDocument);
    }

    private static NormalizedResource Build(ClinicalResourceType type, JsonObject content, Resource resource, ClinicalSource source,
        string? author, ValidationStatus validationStatus, NormalizedDocument? document = null)
    {
        var provenance = new Provenance(source.Id, source.EstablishmentId, source.Name, resource.Meta?.LastUpdated, author, validationStatus);
        return new NormalizedResource(type, content.ToJsonString(), provenance, document);
    }

    private static ClinicalDocumentType? DocumentTypeOf(CodeableConcept? type)
    {
        foreach (var coding in type?.Coding ?? [])
        {
            switch (coding.System, coding.Code)
            {
                case (LoincSystem, "18842-5"): return ClinicalDocumentType.DischargeSummary;
                case (LoincSystem, "57133-1"): return ClinicalDocumentType.Referral;
                case (DocumentTypeSystem, "counter-referral"): return ClinicalDocumentType.CounterReferral;
            }
        }

        return null;
    }

    private static string? Interpretation(string? code) => code switch
    {
        null => null,
        "LL" or "HH" => "CRITICAL",
        _ => code
    };

    /// <summary>
    /// Each MVP source belongs to one establishment, so an Organization reference (serviceProvider, custodian)
    /// resolves to the establishment configured for the source.
    /// </summary>
    private static string? EstablishmentOf(ResourceReference? organization, ClinicalSource source) =>
        organization is null || (organization.Reference is null && organization.Identifier is null)
            ? null
            : source.EstablishmentId.ToString();

    private static ValidationStatus VerificationStatus(CodeableConcept? verificationStatus) =>
        verificationStatus?.Coding.FirstOrDefault()?.Code switch
        {
            "confirmed" => ValidationStatus.Validated,
            "unconfirmed" or "provisional" or "differential" => ValidationStatus.NotValidated,
            _ => ValidationStatus.Unknown
        };

    private static string? Text(CodeableConcept? concept) => concept?.Text ?? concept?.Coding.FirstOrDefault()?.Display;

    private static string? Name(ResourceReference? reference, ReferenceNameResolver resolveName)
    {
        if (reference is null)
        {
            return null;
        }

        if (!string.IsNullOrWhiteSpace(reference.Display))
        {
            return reference.Display;
        }

        return reference.Reference is null ? null : resolveName(reference.Reference);
    }

    private static string? Literal(PrimitiveType? element) => element?.JsonValue?.ToString();
}
