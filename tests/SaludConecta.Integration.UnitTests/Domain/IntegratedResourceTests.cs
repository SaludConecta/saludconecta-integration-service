using System.Reflection;
using SaludConecta.Integration.Domain.Resources;

namespace SaludConecta.Integration.UnitTests.Domain;

public sealed class IntegratedResourceTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 15, 0, 0, TimeSpan.Zero);
    private static readonly Provenance Provenance = new("fuente-a", Guid.NewGuid(), "C.S. Santa Rosa", null, "Luis Mendoza", ValidationStatus.Unknown);

    private static IntegratedResource NewResource(string content = """{"description":"Diabetes mellitus tipo 2","code":"E11"}""") =>
        IntegratedResource.Integrate("ris-test", Guid.NewGuid(), Guid.NewGuid(), new SourceResourceKey("fuente-a", "c-1", "1"),
            ClinicalResourceType.Condition, content, Provenance, Now);

    [Fact]
    public void Should_StoreCanonicalContentAndItsHash_When_Integrated()
    {
        var resource = NewResource("""{ "description" : "Diabetes mellitus tipo 2", "code":"E11" }""");

        Assert.Equal("""{"code":"E11","description":"Diabetes mellitus tipo 2"}""", resource.Content);
        Assert.Equal(ContentHasher.Compute(resource.Content), resource.ContentHash);
        Assert.Equal(ResourceIntegrationStatus.Current, resource.Status);
        Assert.True(resource.HasIntactContent());
    }

    [Fact]
    public void Should_DetectDiscrepancy_When_ContentChangedOutsideTheDomain()
    {
        var resource = NewResource();
        typeof(IntegratedResource).GetProperty(nameof(IntegratedResource.Content), BindingFlags.Instance | BindingFlags.Public)!
            .SetValue(resource, """{"code":"E10","description":"Diabetes mellitus tipo 1"}""");

        Assert.False(resource.HasIntactContent());
    }

    [Fact]
    public void Should_RecoverIntegrity_When_RestoredFromSource()
    {
        var resource = NewResource();
        resource.MarkIntegrityFailed();

        resource.RestoreFromSource("""{"code":"E11","description":"Diabetes mellitus tipo 2"}""", Provenance, Now.AddMinutes(1));

        Assert.Equal(ResourceIntegrationStatus.Current, resource.Status);
        Assert.True(resource.HasIntactContent());
    }

    [Fact]
    public void Should_BecomeHistorical_When_Superseded()
    {
        var resource = NewResource();

        resource.Supersede();

        Assert.Equal(ResourceIntegrationStatus.Superseded, resource.Status);
    }
}
