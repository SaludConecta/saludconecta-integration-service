using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace SaludConecta.Integration.IntegrationTests.Infrastructure;

/// <summary>RS256 tokens shaped like the ones IAM issues (issuer saludconecta-iam, audience saludconecta-api).</summary>
public sealed class TestTokens
{
    public static readonly Guid LuisAccountId = Guid.Parse("44444444-0000-0000-0000-000000000002");

    public RsaSecurityKey SigningKey { get; } = new(RSA.Create(2048)) { KeyId = "test-key" };

    public string Professional(Guid? accountId = null) => Create("PROFESSIONAL", accountId ?? LuisAccountId, new() { ["establishmentId"] = "11111111-0000-0000-0000-000000000001" });

    public string Patient(Guid patientId) => Create("PATIENT", Guid.NewGuid(), new() { ["patientId"] = patientId.ToString() });

    public string Service() => Create("SERVICE", Guid.NewGuid(), []);

    public string Create(string role, Guid subject, Dictionary<string, object> extraClaims, string issuer = "saludconecta-iam", SecurityKey? key = null)
    {
        var claims = new Dictionary<string, object>(extraClaims)
        {
            ["sub"] = subject.ToString(),
            ["role"] = role,
            ["sid"] = Guid.NewGuid().ToString()
        };
        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = issuer,
            Audience = "saludconecta-api",
            Claims = claims,
            Expires = DateTime.UtcNow.AddMinutes(10),
            SigningCredentials = new SigningCredentials(key ?? SigningKey, SecurityAlgorithms.RsaSha256)
        });
    }
}
