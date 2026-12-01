using System.Net;
using System.Text;
using System.Text.Json;
using Hl7.Fhir.Model;
using Hl7.Fhir.Serialization;

namespace SaludConecta.Integration.IntegrationTests.Infrastructure;

/// <summary>
/// Minimal read-only FHIR R4 server over the seed bundles (Patient search by identifier, compartment search by
/// patient and read by id). It can be switched off to simulate an unavailable source.
/// </summary>
public sealed class FakeFhirServer(string sourceId)
{
    public static readonly JsonSerializerOptions FhirJson = new JsonSerializerOptions().ForFhir();

    private readonly object _lock = new();
    private readonly Dictionary<(string Type, string Id), Resource> _resources = [];
    private readonly List<(string Type, string PatientId, Resource Resource)> _extraSearchResults = [];
    private readonly List<Patient> _extraPatientMatches = [];

    public string SourceId { get; } = sourceId;
    public bool IsDown { get; set; }
    public List<string> Requests { get; } = [];

    public void Reset()
    {
        lock (_lock)
        {
            IsDown = false;
            Requests.Clear();
            _resources.Clear();
            _extraSearchResults.Clear();
            _extraPatientMatches.Clear();
            var path = Path.Combine(ContractsDirectory(), "seed", "fhir", $"{SourceId}.bundle.json");
            var bundle = JsonSerializer.Deserialize<Bundle>(File.ReadAllText(path), FhirJson)!;
            foreach (var resource in bundle.Entry.Select(entry => entry.Resource!))
            {
                Put(resource, "1");
            }
        }
    }

    /// <summary>Stores (or replaces) a resource with the given versionId.</summary>
    public void Put(Resource resource, string versionId)
    {
        lock (_lock)
        {
            resource.Meta = new Meta { VersionId = versionId, LastUpdated = new DateTimeOffset(2026, 11, 30, 12, 0, 0, TimeSpan.Zero) };
            _resources[(resource.TypeName, resource.Id!)] = resource;
        }
    }

    public T Get<T>(string id) where T : Resource
    {
        lock (_lock)
        {
            return (T)_resources[(typeof(T).Name, id)].DeepCopy();
        }
    }

    /// <summary>Simulates a server that returns an extra resource in a patient's compartment search.</summary>
    public void AddToCompartmentSearch(string searchedType, string patientId, Resource resource)
    {
        resource.Meta = new Meta { VersionId = "1" };
        lock (_lock)
        {
            _extraSearchResults.Add((searchedType, patientId, resource));
        }
    }

    /// <summary>Simulates a sloppy identifier search that also returns another patient.</summary>
    public void AddToPatientSearch(Patient patient)
    {
        lock (_lock)
        {
            _extraPatientMatches.Add(patient);
        }
    }

    public HttpResponseMessage Handle(HttpRequestMessage request)
    {
        var uri = request.RequestUri!;
        lock (_lock)
        {
            Requests.Add(request.Method + " " + uri.PathAndQuery);
        }

        if (IsDown)
        {
            throw new HttpRequestException("Connection refused (simulated source outage).");
        }

        var path = uri.AbsolutePath;
        var relative = path[(path.IndexOf("/fhir", StringComparison.Ordinal) + "/fhir".Length)..].Trim('/');
        var segments = relative.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var query = ParseQuery(uri.Query);

        lock (_lock)
        {
            if (segments.Length == 1)
            {
                return Json(Search(segments[0], query));
            }

            if (segments.Length >= 2 && _resources.TryGetValue((segments[0], segments[1]), out var resource))
            {
                return Json(resource);
            }
        }

        return new HttpResponseMessage(HttpStatusCode.NotFound)
        {
            Content = new StringContent("""{"resourceType":"OperationOutcome","issue":[{"severity":"error","code":"not-found"}]}""", Encoding.UTF8, "application/fhir+json")
        };
    }

    private Bundle Search(string type, IReadOnlyDictionary<string, string> query)
    {
        IEnumerable<Resource> matches;
        if (type == "Patient" && query.TryGetValue("identifier", out var identifier))
        {
            var parts = identifier.Split('|', 2);
            matches = _resources.Values.OfType<Patient>()
                .Where(patient => patient.Identifier.Any(candidate => candidate.System == parts[0] && candidate.Value == parts[1]))
                .Cast<Resource>()
                .Concat(_extraPatientMatches);
        }
        else if (query.TryGetValue("patient", out var patientReference))
        {
            var patientId = patientReference.Replace("Patient/", string.Empty, StringComparison.Ordinal);
            matches = _resources.Values
                .Where(resource => resource.TypeName == type && PatientOf(resource) == patientId)
                .Concat(_extraSearchResults.Where(extra => extra.Type == type && extra.PatientId == patientId).Select(extra => extra.Resource));
        }
        else
        {
            matches = [];
        }

        var list = matches.ToList();
        return new Bundle
        {
            Type = Bundle.BundleType.Searchset,
            Total = list.Count,
            Entry = list.Select(resource => new Bundle.EntryComponent
            {
                FullUrl = $"http://{SourceId}.test/fhir/{resource.TypeName}/{resource.Id}",
                Resource = resource,
                Search = new Bundle.SearchComponent { Mode = Bundle.SearchEntryMode.Match }
            }).ToList()
        };
    }

    private static string? PatientOf(Resource resource)
    {
        var reference = resource switch
        {
            AllergyIntolerance allergy => allergy.Patient?.Reference,
            Condition condition => condition.Subject?.Reference,
            MedicationStatement medication => medication.Subject?.Reference,
            Observation observation => observation.Subject?.Reference,
            Encounter encounter => encounter.Subject?.Reference,
            DocumentReference document => document.Subject?.Reference,
            Immunization immunization => immunization.Patient?.Reference,
            _ => null
        };
        return reference?.Replace("Patient/", string.Empty, StringComparison.Ordinal);
    }

    private static Dictionary<string, string> ParseQuery(string query) =>
        query.TrimStart('?')
            .Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(pair => pair.Split('=', 2))
            .ToDictionary(pair => Uri.UnescapeDataString(pair[0]), pair => pair.Length > 1 ? Uri.UnescapeDataString(pair[1].Replace('+', ' ')) : string.Empty);

    private static HttpResponseMessage Json(Resource resource) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(JsonSerializer.Serialize(resource, FhirJson), Encoding.UTF8, "application/fhir+json")
    };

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
