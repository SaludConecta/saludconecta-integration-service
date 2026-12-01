using System.Net.Http.Json;
using System.Text.Json;

namespace SaludConecta.Integration.IntegrationTests.Infrastructure;

[Collection(IntegrationCollection.Name)]
public abstract class IntegrationTestBase(IntegrationServiceFixture fixture) : IAsyncLifetime
{
    protected IntegrationServiceFixture Fixture { get; } = fixture;
    protected FakeExternalServices External => Fixture.External;

    public Task InitializeAsync() => Fixture.ResetAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    protected HttpClient Professional() => Fixture.CreateClient(Fixture.Tokens.Professional());

    protected HttpClient Service() => Fixture.CreateClient(Fixture.Tokens.Service());

    /// <summary>POST /api/v1/integration-runs and wait until the run leaves RUNNING.</summary>
    protected async Task<JsonElement> RunAndWaitAsync(Guid patientId)
    {
        using var client = Professional();
        var response = await client.PostAsJsonAsync("/api/v1/integration-runs", new { patientId });
        Assert.Equal(System.Net.HttpStatusCode.Accepted, response.StatusCode);
        var created = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("RUNNING", created.GetProperty("status").GetString());
        return await WaitForRunAsync(created.GetProperty("runId").GetGuid());
    }

    protected async Task<JsonElement> WaitForRunAsync(Guid runId)
    {
        using var client = Professional();
        var deadline = DateTime.UtcNow.AddSeconds(45);
        while (DateTime.UtcNow < deadline)
        {
            var run = await client.GetFromJsonAsync<JsonElement>($"/api/v1/integration-runs/{runId}");
            if (run.GetProperty("status").GetString() != "RUNNING")
            {
                return run;
            }

            await Task.Delay(250);
        }

        throw new TimeoutException($"Run {runId} did not finish.");
    }

    protected async Task<List<JsonElement>> IntegratedResourcesAsync(Guid patientId, string? type = null)
    {
        using var client = Service();
        var url = $"/internal/v1/patients/{patientId}/integrated-resources" + (type is null ? string.Empty : $"?type={type}");
        return await client.GetFromJsonAsync<List<JsonElement>>(url) ?? [];
    }
}
