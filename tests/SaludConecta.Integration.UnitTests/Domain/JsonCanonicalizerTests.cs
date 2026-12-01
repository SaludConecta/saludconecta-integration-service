using SaludConecta.Integration.Domain.Resources;

namespace SaludConecta.Integration.UnitTests.Domain;

public sealed class JsonCanonicalizerTests
{
    [Fact]
    public void Should_MatchRfc8785Example_When_CanonicalizingSampleFromSpecification()
    {
        // RFC 8785 section 3.2.4 sample. JSON escapes are assembled at run time so the source holds no unicode escapes.
        const string backslash = "\\";
        static string Escape(string hex) => backslash + "u" + hex;
        var euro = ((char)0x20AC).ToString();
        var value = Escape("20ac") + "$" + Escape("000F") + Escape("000a") + "A'" + Escape("0042") + Escape("0022") + Escape("005c")
                    + backslash + backslash + backslash + "\"" + backslash + "/";
        var input = "{\"numbers\":[333333333.33333329,1E30,4.50,2e-3,0.000000000000000000000000001],\"string\":\"" + value + "\",\"literals\":[null,true,false]}";
        var expectedString = euro + "$" + backslash + "u000f" + backslash + "n" + "A'B" + backslash + "\"" + backslash + backslash + backslash + backslash + backslash + "\"" + "/";

        var canonical = JsonCanonicalizer.Canonicalize(input);

        Assert.Equal("{\"literals\":[null,true,false],\"numbers\":[333333333.3333333,1e+30,4.5,0.002,1e-27],\"string\":\"" + expectedString + "\"}", canonical);
    }

    [Fact]
    public void Should_SortPropertiesByCodeUnits_When_ObjectsAreNested()
    {
        var canonical = JsonCanonicalizer.Canonicalize("""{ "b": { "z": 1, "a": [ { "y": 2, "x": 1 } ] }, "a": null }""");

        Assert.Equal("""{"a":null,"b":{"a":[{"x":1,"y":2}],"z":1}}""", canonical);
    }

    [Theory]
    [InlineData(0d, "0")]
    [InlineData(420d, "420")]
    [InlineData(8.4d, "8.4")]
    [InlineData(-1.5d, "-1.5")]
    [InlineData(1e21d, "1e+21")]
    [InlineData(1e20d, "100000000000000000000")]
    [InlineData(0.000001d, "0.000001")]
    [InlineData(0.0000001d, "1e-7")]
    [InlineData(123456789.125d, "123456789.125")]
    public void Should_FormatAsEcmaScript_When_SerializingNumbers(double value, string expected)
    {
        Assert.Equal(expected, JsonCanonicalizer.FormatNumber(value));
    }

    [Fact]
    public void Should_KeepNonAsciiCharacters_When_SerializingStrings()
    {
        Assert.Equal("""{"name":"Huamán"}""", JsonCanonicalizer.Canonicalize("""{"name":"Huamán"}"""));
    }
}

public sealed class JsonCanonicalizerNegativeZeroTests
{
    [Fact]
    public void Should_WriteZero_When_NumberIsNegativeZero()
    {
        Assert.Equal("0", JsonCanonicalizer.FormatNumber(-0.0d));
    }
}
