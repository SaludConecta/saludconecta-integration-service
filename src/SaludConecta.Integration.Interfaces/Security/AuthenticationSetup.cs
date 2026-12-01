using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace SaludConecta.Integration.Interfaces.Security;

public static class AuthenticationSetup
{
    /// <summary>RS256 JWT issued by IAM, validated again by this service (defense in depth).</summary>
    public static IServiceCollection AddJwtAuthentication(this IServiceCollection services, IConfiguration configuration)
    {
        var issuer = configuration["Auth:Issuer"] ?? "saludconecta-iam";
        var audience = configuration["Auth:Audience"] ?? "saludconecta-api";
        var jwksUrl = configuration["Auth:JwksUrl"];

        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(options =>
            {
                options.MapInboundClaims = false;
                options.RequireHttpsMetadata = false;
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidIssuer = issuer,
                    ValidAudience = audience,
                    ValidateIssuer = true,
                    ValidateAudience = true,
                    ValidateLifetime = true,
                    ValidateIssuerSigningKey = true,
                    ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
                    RoleClaimType = "role",
                    NameClaimType = "sub",
                    ClockSkew = TimeSpan.FromSeconds(30)
                };
                if (!string.IsNullOrWhiteSpace(jwksUrl))
                {
                    options.ConfigurationManager = new ConfigurationManager<OpenIdConnectConfiguration>(
                        jwksUrl,
                        new JwksConfigurationRetriever(),
                        new HttpDocumentRetriever { RequireHttps = jwksUrl.StartsWith("https", StringComparison.OrdinalIgnoreCase) });
                }
            });

        services.AddAuthorizationBuilder()
            .AddPolicy(Policies.Professional, policy => policy.RequireAuthenticatedUser().RequireRole(Roles.Professional))
            .AddPolicy(Policies.Service, policy => policy.RequireAuthenticatedUser().RequireRole(Roles.Service));
        return services;
    }
}
