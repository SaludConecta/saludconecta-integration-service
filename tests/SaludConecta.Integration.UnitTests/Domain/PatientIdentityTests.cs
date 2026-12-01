using SaludConecta.Integration.Domain.Patients;

namespace SaludConecta.Integration.UnitTests.Domain;

public sealed class PatientIdentityTests
{
    private static readonly PatientIdentity Rosa = new(Guid.NewGuid(), DocumentType.Dni, "70000001");

    [Fact]
    public void Should_Match_When_TypeAndNumberAreEqual()
    {
        Assert.True(Rosa.Matches([new PatientIdentifier("urn:pe:dni", "70000001")]));
    }

    [Fact]
    public void Should_NotMatch_When_NumberDiffers()
    {
        Assert.False(Rosa.Matches([new PatientIdentifier("urn:pe:dni", "70000002")]));
    }

    [Fact]
    public void Should_NotMatch_When_DocumentTypeDiffers()
    {
        Assert.False(Rosa.Matches([new PatientIdentifier("urn:pe:ce", "70000001")]));
        Assert.False(Rosa.Matches([new PatientIdentifier(null, "70000001")]));
    }

    [Fact]
    public void Should_UseCeSystem_When_DocumentIsCarneDeExtranjeria()
    {
        var identity = new PatientIdentity(Guid.NewGuid(), DocumentType.Ce, "000123456");

        Assert.Equal("urn:pe:ce", identity.IdentifierSystem);
        Assert.True(identity.Matches([new PatientIdentifier("urn:pe:ce", "000123456")]));
    }

    [Fact]
    public void Should_NeverMatch_When_DocumentTypeHasNoFhirSystem()
    {
        var identity = new PatientIdentity(Guid.NewGuid(), DocumentType.Passport, "AB123");

        Assert.Null(identity.IdentifierSystem);
        Assert.False(identity.Matches([new PatientIdentifier(null, "AB123")]));
    }
}
