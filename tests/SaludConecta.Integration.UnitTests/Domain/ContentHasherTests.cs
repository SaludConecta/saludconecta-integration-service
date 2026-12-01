using SaludConecta.Integration.Domain.Resources;

namespace SaludConecta.Integration.UnitTests.Domain;

public sealed class ContentHasherTests
{
    [Fact]
    public void Should_ProduceSameHash_When_ContentDiffersOnlyInFormatting()
    {
        var first = ContentHasher.Compute("""{"value": 182, "unit": "mg/dL"}""");
        var second = ContentHasher.Compute("""{ "unit":"mg/dL","value":182.0 }""");

        Assert.Equal(first, second);
        Assert.Matches("^[0-9a-f]{64}$", first);
    }

    [Fact]
    public void Should_ProduceDifferentHash_When_ContentChanges()
    {
        Assert.NotEqual(ContentHasher.Compute("""{"value":182}"""), ContentHasher.Compute("""{"value":183}"""));
    }

    [Fact]
    public void Should_HashCanonicalUtf8Bytes_When_Computing()
    {
        // SHA-256 of {"a":1}
        Assert.Equal("015abd7f5cc57a2dd94b7590f04ad8084273905ee33ec5cebeae62276a97f862", ContentHasher.Compute("""{ "a" : 1 }"""));
    }
}
