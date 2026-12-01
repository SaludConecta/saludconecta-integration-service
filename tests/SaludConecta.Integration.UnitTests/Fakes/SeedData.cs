using System.Text.Json;
using Hl7.Fhir.Model;
using Hl7.Fhir.Serialization;
using SaludConecta.Integration.Application.Ports;
using SaludConecta.Integration.Domain.Patients;
using SaludConecta.Integration.Domain.Sources;
using SaludConecta.Integration.Infrastructure.Fhir;

namespace SaludConecta.Integration.UnitTests.Fakes;

/// <summary>Fictitious seed data of ../saludconecta-contracts (bundles of fuente-a and fuente-b).</summary>
public static class SeedData
{
    public static readonly Guid RosaId = Guid.Parse("22222222-0000-0000-0000-000000000001");
    public static readonly Guid PedroId = Guid.Parse("22222222-0000-0000-0000-000000000002");

    public static readonly ClinicalSource SourceA = new("fuente-a", "ris-test", "C.S. Santa Rosa", Guid.Parse("11111111-0000-0000-0000-000000000001"), "http://fuente-a.test/fhir");
    public static readonly ClinicalSource SourceB = new("fuente-b", "ris-test", "Hospital Regional", Guid.Parse("11111111-0000-0000-0000-000000000002"), "http://fuente-b.test/fhir");

    public static readonly PatientIdentity Rosa = new(RosaId, DocumentType.Dni, "70000001");

    private static readonly JsonSerializerOptions FhirJson = new JsonSerializerOptions().ForFhir();

    public static IReadOnlyList<Resource> LoadBundle(string sourceId)
    {
        var path = Path.Combine(ContractsDirectory(), "seed", "fhir", $"{sourceId}.bundle.json");
        var bundle = JsonSerializer.Deserialize<Bundle>(File.ReadAllText(path), FhirJson)!;
        return bundle.Entry.Select(entry => entry.Resource!).ToList();
    }

    /// <summary>What a responding source returns for a patient, built from the seed bundle (versionId "1").</summary>
    public static SourceFetchResult RecordFor(ClinicalSource source, string patientFhirId, Func<Resource, bool>? filter = null)
    {
        var resources = LoadBundle(source.Id);
        var names = resources
            .Where(resource => resource is Practitioner or Organization)
            .ToDictionary(resource => $"{resource.TypeName}/{resource.Id}", resource => resource switch
            {
                Practitioner practitioner => practitioner.Name[0].Text ?? string.Empty,
                Organization organization => organization.Name ?? string.Empty,
                _ => string.Empty
            });
        var patients = resources.OfType<Patient>()
            .Where(patient => patient.Id == patientFhirId)
            .Select(patient => new SourcePatient(patient.Id!, patient.Identifier.Select(identifier => new PatientIdentifier(identifier.System, identifier.Value)).ToList()))
            .ToList();
        var clinical = resources
            .Where(resource => FhirResourceNormalizer.PatientFhirId(resource) == patientFhirId)
            .Where(resource => filter?.Invoke(resource) ?? true)
            .Select(resource => ToSourceResource(resource, source, names, "1"))
            .ToList();
        return SourceFetchResult.Responded(patients, clinical);
    }

    public static SourceResource ToSourceResource(Resource resource, ClinicalSource source, IReadOnlyDictionary<string, string>? names, string versionId) =>
        new(resource.TypeName, resource.Id!, versionId, FhirResourceNormalizer.PatientFhirId(resource),
            FhirResourceNormalizer.Normalize(resource, source, reference => names?.GetValueOrDefault(reference)));

    public static string ContractsDirectory()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var candidate = Path.Combine(directory.FullName, "saludconecta-contracts");
            if (Directory.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new DirectoryNotFoundException("../saludconecta-contracts was not found next to this repository.");
    }
}
