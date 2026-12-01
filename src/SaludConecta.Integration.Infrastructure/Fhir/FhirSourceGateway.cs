using Hl7.Fhir.Model;
using Hl7.Fhir.Rest;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Polly.CircuitBreaker;
using Polly.Timeout;
using SaludConecta.Integration.Application.Ports;
using SaludConecta.Integration.Domain.Patients;
using SaludConecta.Integration.Domain.Resources;
using SaludConecta.Integration.Domain.Sources;
using SaludConecta.Integration.Infrastructure.Configuration;
using Task = System.Threading.Tasks.Task;

namespace SaludConecta.Integration.Infrastructure.Fhir;

/// <summary>
/// Read-only FHIR R4 access with the Firely SDK. Every HTTP call goes through the "fhir" client, whose resilience
/// pipeline (timeout, retries with backoff, circuit breaker) is selected per source authority.
/// </summary>
public sealed class FhirSourceGateway(
    IHttpClientFactory httpClientFactory,
    IOptions<FhirOptions> options,
    ILogger<FhirSourceGateway> logger) : IFhirSourceGateway
{
    public const string HttpClientName = "fhir";

    private static readonly string[] CompartmentResourceTypes =
        ["AllergyIntolerance", "Condition", "MedicationStatement", "Observation", "Encounter", "DocumentReference"];

    public async Task<SourceFetchResult> FetchPatientRecordAsync(ClinicalSource source, PatientIdentity identity, CancellationToken cancellationToken)
    {
        try
        {
            using var client = CreateClient(source);
            var pageSize = options.Value.PageSize;
            var patientSearch = new SearchParams()
                .Where($"identifier={identity.IdentifierSystem}|{identity.DocumentNumber}")
                .LimitTo(pageSize);
            var patients = (await ReadAllPagesAsync(client, await client.SearchAsync<Patient>(patientSearch, cancellationToken), cancellationToken))
                .OfType<Patient>()
                .ToList();

            var sourcePatients = patients
                .Where(patient => patient.Id is not null)
                .Select(patient => new SourcePatient(patient.Id!, patient.Identifier.Select(identifier => new PatientIdentifier(identifier.System, identifier.Value)).ToList()))
                .ToList();

            // Only the compartments of patients whose identifier matches are read (TS006).
            var resources = new List<Resource>();
            foreach (var patient in sourcePatients.Where(candidate => identity.Matches(candidate.Identifiers)))
            {
                foreach (var resourceType in CompartmentResourceTypes)
                {
                    var search = new SearchParams().Where($"patient=Patient/{patient.FhirId}").LimitTo(pageSize);
                    var bundle = await client.SearchAsync(search, resourceType, cancellationToken);
                    resources.AddRange(await ReadAllPagesAsync(client, bundle, cancellationToken));
                }
            }

            var unique = resources
                .Where(resource => resource.Id is not null)
                .DistinctBy(resource => (resource.TypeName, resource.Id))
                .ToList();
            var names = await ResolveNamesAsync(client, unique, cancellationToken);
            var sourceResources = unique.Select(resource => ToSourceResource(resource, source, names)).ToList();
            return SourceFetchResult.Responded(sourcePatients, sourceResources);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            var (status, code) = Classify(exception);
            logger.LogWarning("Source {SourceId} failed while reading a patient record: {ErrorCode} ({ExceptionType})", source.Id, code, exception.GetType().Name);
            return SourceFetchResult.Failed(status, code);
        }
    }

    public async Task<SourceResourceFetchResult> FetchResourceAsync(ClinicalSource source, ClinicalResourceType resourceType, string fhirId, CancellationToken cancellationToken)
    {
        try
        {
            using var client = CreateClient(source);
            var resource = await client.ReadAsync<Resource>($"{resourceType}/{fhirId}", ct: cancellationToken);
            if (resource is null)
            {
                return new SourceResourceFetchResult(SourceFetchStatus.Error, "NOT_FOUND", null);
            }

            var names = await ResolveNamesAsync(client, [resource], cancellationToken);
            return new SourceResourceFetchResult(SourceFetchStatus.Responded, null, ToSourceResource(resource, source, names));
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            var (status, code) = Classify(exception);
            logger.LogWarning("Source {SourceId} failed while reading {ResourceType}/{FhirId}: {ErrorCode} ({ExceptionType})", source.Id, resourceType, fhirId, code, exception.GetType().Name);
            return new SourceResourceFetchResult(status, code, null);
        }
    }

    public async Task<DocumentFetchResult> FetchDocumentContentAsync(ClinicalSource source, string documentReferenceFhirId, CancellationToken cancellationToken)
    {
        try
        {
            using var client = CreateClient(source);
            var document = await client.ReadAsync<DocumentReference>($"DocumentReference/{documentReferenceFhirId}", ct: cancellationToken);
            var attachment = document?.Content.FirstOrDefault()?.Attachment;
            if (attachment is null)
            {
                return DocumentFetchResult.Failed(SourceFetchStatus.Error, "NO_CONTENT");
            }

            if (attachment.Data is { Length: > 0 } data)
            {
                return DocumentFetchResult.Retrieved(data, attachment.ContentType ?? "application/octet-stream");
            }

            if (string.IsNullOrWhiteSpace(attachment.Url))
            {
                return DocumentFetchResult.Failed(SourceFetchStatus.Error, "NO_CONTENT");
            }

            var url = Uri.TryCreate(attachment.Url, UriKind.Absolute, out var absolute)
                ? absolute
                : new Uri(new Uri(source.BaseUrl.TrimEnd('/') + "/"), attachment.Url);
            using var http = httpClientFactory.CreateClient(HttpClientName);
            using var response = await http.GetAsync(url, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                var status = (int)response.StatusCode >= 500 ? SourceFetchStatus.Unavailable : SourceFetchStatus.Error;
                return DocumentFetchResult.Failed(status, $"HTTP_{(int)response.StatusCode}");
            }

            var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken);
            var contentType = attachment.ContentType ?? response.Content.Headers.ContentType?.MediaType ?? "application/octet-stream";
            return DocumentFetchResult.Retrieved(bytes, contentType);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            var (status, code) = Classify(exception);
            logger.LogWarning("Source {SourceId} failed while reading document {FhirId}: {ErrorCode} ({ExceptionType})", source.Id, documentReferenceFhirId, code, exception.GetType().Name);
            return DocumentFetchResult.Failed(status, code);
        }
    }

    private FhirClient CreateClient(ClinicalSource source)
    {
        var settings = new FhirClientSettings
        {
            PreferredFormat = ResourceFormat.Json,
            VerifyFhirVersion = false,
            Timeout = 120_000
        };
        return new FhirClient(new Uri(source.BaseUrl), httpClientFactory.CreateClient(HttpClientName), settings);
    }

    private static async Task<List<Resource>> ReadAllPagesAsync(FhirClient client, Bundle? bundle, CancellationToken cancellationToken)
    {
        var resources = new List<Resource>();
        var pages = 0;
        while (bundle is not null && pages++ < 50)
        {
            resources.AddRange(bundle.Entry
                .Where(entry => entry.Resource is not null and not OperationOutcome)
                .Select(entry => entry.Resource!));
            bundle = bundle.NextLink is null ? null : await client.ContinueAsync(bundle, PageDirection.Next, cancellationToken);
        }

        return resources;
    }

    /// <summary>Reads referenced Practitioner and Organization resources to show the author's name.</summary>
    private async Task<Dictionary<string, string>> ResolveNamesAsync(FhirClient client, IReadOnlyList<Resource> resources, CancellationToken cancellationToken)
    {
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var named in resources)
        {
            var name = NameOf(named);
            if (name is not null)
            {
                names[$"{named.TypeName}/{named.Id}"] = name;
            }
        }

        var references = resources
            .SelectMany(ReferencesOf)
            .Where(reference => reference.StartsWith("Practitioner/", StringComparison.Ordinal) || reference.StartsWith("Organization/", StringComparison.Ordinal))
            .Where(reference => !names.ContainsKey(reference))
            .Distinct(StringComparer.Ordinal)
            .ToList();
        foreach (var reference in references)
        {
            try
            {
                var resource = await client.ReadAsync<Resource>(reference, ct: cancellationToken);
                var name = resource is null ? null : NameOf(resource);
                if (name is not null)
                {
                    names[reference] = name;
                }
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
            {
                // The author name is optional; the resource is still integrated without it.
                logger.LogDebug("Reference {Reference} could not be resolved ({ExceptionType})", reference, exception.GetType().Name);
            }
        }

        return names;
    }

    private static IEnumerable<string> ReferencesOf(Resource resource)
    {
        IEnumerable<ResourceReference?> references = resource switch
        {
            AllergyIntolerance allergy => [allergy.Recorder, allergy.Asserter],
            Condition condition => [condition.Recorder, condition.Asserter],
            MedicationStatement medication => [medication.InformationSource],
            Observation observation => [observation.Performer.FirstOrDefault()],
            Encounter encounter => [encounter.Participant.FirstOrDefault()?.Individual],
            DocumentReference document => [document.Author.FirstOrDefault()],
            _ => []
        };
        return references
            .Where(reference => reference?.Reference is not null && string.IsNullOrWhiteSpace(reference.Display))
            .Select(reference => reference!.Reference!);
    }

    private static string? NameOf(Resource resource) => resource switch
    {
        Practitioner practitioner => practitioner.Name.FirstOrDefault() is { } name
            ? name.Text ?? string.Join(' ', name.Given.Append(name.Family).Where(part => !string.IsNullOrWhiteSpace(part)))
            : null,
        Organization organization => organization.Name,
        _ => null
    };

    private static SourceResource ToSourceResource(Resource resource, ClinicalSource source, IReadOnlyDictionary<string, string> names)
    {
        var normalized = FhirResourceNormalizer.Normalize(resource, source, reference => names.GetValueOrDefault(reference));
        var versionId = resource.Meta?.VersionId;
        if (string.IsNullOrWhiteSpace(versionId))
        {
            // Sources without versionId: the content hash identifies the version, so unchanged content is not duplicated.
            versionId = normalized is null ? "unversioned" : "hash-" + ContentHasher.Compute(normalized.ContentJson)[..16];
        }

        return new SourceResource(resource.TypeName, resource.Id!, versionId, FhirResourceNormalizer.PatientFhirId(resource), normalized);
    }

    private static (SourceFetchStatus Status, string Code) Classify(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            switch (current)
            {
                case BrokenCircuitException:
                    return (SourceFetchStatus.Unavailable, "CIRCUIT_OPEN");
                case TimeoutRejectedException:
                case TimeoutException:
                case TaskCanceledException:
                    return (SourceFetchStatus.Unavailable, "TIMEOUT");
                case FhirOperationException fhir:
                    var code = (int)fhir.Status;
                    return code is >= 500 or 408 or 429
                        ? (SourceFetchStatus.Unavailable, $"HTTP_{code}")
                        : (SourceFetchStatus.Error, $"HTTP_{code}");
                case HttpRequestException:
                    return (SourceFetchStatus.Unavailable, "CONNECTION_FAILED");
            }
        }

        return (SourceFetchStatus.Error, "INVALID_RESPONSE");
    }
}
