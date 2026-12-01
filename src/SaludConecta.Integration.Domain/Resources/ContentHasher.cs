using System.Security.Cryptography;
using System.Text;

namespace SaludConecta.Integration.Domain.Resources;

/// <summary>Resource hash (TS022): SHA-256 over the JCS form of the normalized content, as lowercase hex.</summary>
public static class ContentHasher
{
    public static string Compute(string normalizedContentJson)
    {
        var canonical = JsonCanonicalizer.Canonicalize(normalizedContentJson);
        return ComputeBytes(Encoding.UTF8.GetBytes(canonical));
    }

    public static string ComputeBytes(ReadOnlySpan<byte> bytes) =>
        Convert.ToHexStringLower(SHA256.HashData(bytes));
}
