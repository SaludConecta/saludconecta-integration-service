using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.Extensions.Options;
using SaludConecta.Integration.Application.Errors;
using SaludConecta.Integration.Infrastructure.Configuration;

namespace SaludConecta.Integration.Infrastructure.Http;

/// <summary>Service token (client credentials) issued by IAM, cached until shortly before it expires.</summary>
public sealed class ServiceTokenProvider(IHttpClientFactory httpClientFactory, IOptions<ServiceClientOptions> options, TimeProvider timeProvider)
{
    public const string HttpClientName = "iam-token";

    private readonly SemaphoreSlim _lock = new(1, 1);
    private string? _token;
    private DateTimeOffset _expiresAt;

    public async Task<string> GetTokenAsync(CancellationToken cancellationToken)
    {
        if (_token is not null && timeProvider.GetUtcNow() < _expiresAt)
        {
            return _token;
        }

        await _lock.WaitAsync(cancellationToken);
        try
        {
            if (_token is not null && timeProvider.GetUtcNow() < _expiresAt)
            {
                return _token;
            }

            var client = httpClientFactory.CreateClient(HttpClientName);
            using var response = await client.PostAsJsonAsync("internal/v1/service-tokens",
                new { clientId = options.Value.ClientId, clientSecret = options.Value.ClientSecret }, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                throw new DependencyUnavailableException("iam-service", $"IAM rejected the service token request ({(int)response.StatusCode}).");
            }

            var token = await response.Content.ReadFromJsonAsync<ServiceTokenResponse>(cancellationToken)
                ?? throw new DependencyUnavailableException("iam-service", "IAM returned an empty service token.");
            _token = token.AccessToken;
            _expiresAt = timeProvider.GetUtcNow().AddSeconds(Math.Max(0, token.ExpiresIn - 30));
            return _token;
        }
        finally
        {
            _lock.Release();
        }
    }

    public void Invalidate() => _token = null;

    private sealed record ServiceTokenResponse(string AccessToken, int ExpiresIn, string Role);
}

/// <summary>Adds the service token to calls to <c>/internal/v1/*</c> of other services.</summary>
public sealed class ServiceTokenHandler(ServiceTokenProvider tokenProvider) : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await tokenProvider.GetTokenAsync(cancellationToken));
        var response = await base.SendAsync(request, cancellationToken);
        if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized)
        {
            tokenProvider.Invalidate();
        }

        return response;
    }
}
