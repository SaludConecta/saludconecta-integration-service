using System.Reflection;
using Microsoft.Extensions.Logging.Abstractions;
using SaludConecta.Integration.Application.Events;
using SaludConecta.Integration.Application.Ports;
using SaludConecta.Integration.Application.Resources;
using SaludConecta.Integration.Domain.Resources;
using SaludConecta.Integration.UnitTests.Fakes;

namespace SaludConecta.Integration.UnitTests.Application;

public sealed class IntegratedResourcesHandlersTests
{
    private readonly ApplicationHarness _harness = new();

    private GetIntegratedResourcesQueryHandler QueryHandler() =>
        new(_harness.Resources, _harness.Outbox, _harness.Store, _harness.Queue, _harness.Correlation, _harness.Time, NullLogger<GetIntegratedResourcesQueryHandler>.Instance);

    private RepairIntegratedResourceCommandHandler RepairHandler() =>
        new(_harness.Resources, _harness.Catalog, _harness.Gateway, _harness.Store, _harness.Time, NullLogger<RepairIntegratedResourceCommandHandler>.Instance);

    private static void Tamper(IntegratedResource resource) =>
        typeof(IntegratedResource).GetProperty(nameof(IntegratedResource.Content), BindingFlags.Instance | BindingFlags.Public)!
            .SetValue(resource, resource.Content.Replace("Diabetes mellitus tipo 2", "Diabetes mellitus tipo 1", StringComparison.Ordinal));

    [Fact]
    public async Task Should_ReturnOnlyVerifiedCurrentResources_When_ContentIsIntact()
    {
        _harness.BothSourcesRespondForRosa();
        await _harness.RunForRosaAsync();

        var conditions = await QueryHandler().HandleAsync(new GetIntegratedResourcesQuery(SeedData.RosaId, ClinicalResourceType.Condition, null), CancellationToken.None);

        Assert.Equal(3, conditions.Count);
        Assert.All(conditions, resource => Assert.Equal(ClinicalResourceType.Condition, resource.ResourceType));
        Assert.DoesNotContain(_harness.Outbox.Events, recorded => recorded.EventType == IntegrationEventTypes.IntegrityDiscrepancyDetected);
    }

    [Fact]
    public async Task Should_ExcludePublishAndRequestAgain_When_StoredCopyWasAltered()
    {
        _harness.BothSourcesRespondForRosa();
        await _harness.RunForRosaAsync();
        var altered = _harness.Store.Resources.Single(resource => resource.SourceKey.FhirId == "c-rosa-dm2");
        Tamper(altered);

        var resources = await QueryHandler().HandleAsync(new GetIntegratedResourcesQuery(SeedData.RosaId, null, null), CancellationToken.None);

        Assert.DoesNotContain(resources, resource => resource.Id == altered.Id);
        Assert.Equal(ResourceIntegrationStatus.IntegrityFailed, altered.Status);
        var discrepancy = Assert.Single(_harness.Outbox.OfType<IntegrityDiscrepancyDetectedPayload>());
        Assert.Equal((SeedData.RosaId, altered.Id, "Condition"), (discrepancy.PatientId, discrepancy.ResourceId, discrepancy.ResourceType));
        Assert.Equal([altered.Id], _harness.Queue.Enqueued);
    }

    [Fact]
    public async Task Should_RestoreCopyFromSource_When_RepairingSameVersion()
    {
        _harness.BothSourcesRespondForRosa();
        await _harness.RunForRosaAsync();
        var altered = _harness.Store.Resources.Single(resource => resource.SourceKey.FhirId == "c-rosa-dm2");
        Tamper(altered);
        await QueryHandler().HandleAsync(new GetIntegratedResourcesQuery(SeedData.RosaId, null, null), CancellationToken.None);
        var original = _harness.Gateway.Records["fuente-a"].Resources.Single(resource => resource.FhirId == "c-rosa-dm2");
        _harness.Gateway.SingleResources[("fuente-a", "c-rosa-dm2")] = new SourceResourceFetchResult(SourceFetchStatus.Responded, null, original);

        var restored = await RepairHandler().HandleAsync(new RepairIntegratedResourceCommand(altered.Id), CancellationToken.None);

        Assert.True(restored);
        Assert.Contains("resource:fuente-a:Condition/c-rosa-dm2", _harness.Gateway.Calls);
        Assert.Equal(ResourceIntegrationStatus.Current, altered.Status);
        Assert.True(altered.HasIntactContent());
        Assert.Contains("Diabetes mellitus tipo 2", altered.Content);
    }

    [Fact]
    public async Task Should_KeepResourceExcluded_When_SourceDoesNotRespondDuringRepair()
    {
        _harness.BothSourcesRespondForRosa();
        await _harness.RunForRosaAsync();
        var altered = _harness.Store.Resources.Single(resource => resource.SourceKey.FhirId == "c-rosa-dm2");
        Tamper(altered);
        await QueryHandler().HandleAsync(new GetIntegratedResourcesQuery(SeedData.RosaId, null, null), CancellationToken.None);

        var restored = await RepairHandler().HandleAsync(new RepairIntegratedResourceCommand(altered.Id), CancellationToken.None);

        Assert.False(restored);
        Assert.Equal(ResourceIntegrationStatus.IntegrityFailed, altered.Status);
    }
}
