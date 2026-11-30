using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dispatch.Application;
using Dispatch.Integration.Tests.Api;
using Dispatch.Integration.Tests.Persistence;
using Microsoft.Extensions.DependencyInjection;

namespace Dispatch.Integration.Tests.Scenarios;

/// <summary>
/// The whole application (Program.cs wiring, real use cases, Postgres, SSE hub) on the shared Testcontainers database,
/// driven by the world's FakeClock. Seeding goes straight to the repositories; the scenario itself goes through HTTP.
/// Sweeps and metrics are global, not per campaign: tests stay isolated only because each World's clock starts one day
/// earlier than the previous one (PgFixture.NewWorld) and the postgres collection runs tests one at a time.
/// </summary>
public sealed class ScenarioHost : IDisposable
{
    public const string Webhook = "/api/webhooks/telephony/simulated";

    public ScenarioHost(PgFixture fixture)
    {
        World = fixture.NewWorld();
        Factory = new PgApiFactory(fixture, World.Clock);
        Client = Factory.CreateClient();
    }

    public World World { get; }
    public PgApiFactory Factory { get; }
    public HttpClient Client { get; }

    public static string NewId(string prefix) => $"{prefix}-{Guid.NewGuid():N}"[..(prefix.Length + 13)];

    public Task<HttpResponseMessage> IncomingAsync(string campaignId, string providerCallId) =>
        Client.PostAsJsonAsync(Webhook, new { type = "call.incoming", providerCallId, from = "+13055550123", campaignId, product = World.Product });

    /// <summary>Provider webhook for a new call that must ring; returns its id.</summary>
    public async Task<Guid> RingAsync(string campaignId)
    {
        var response = await IncomingAsync(campaignId, NewId("SIM"));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await response.JsonAsync();
        Assert.Equal("RINGING", body.GetProperty("status").GetString());
        return body.GetProperty("callId").GetGuid();
    }

    /// <summary>POST {agentId} to a call route (accept, reject, ack, complete): HTTP status and error code (null on success).</summary>
    public async Task<(HttpStatusCode Status, string? Code)> CallActionAsync(Guid callId, string action, string agentId)
    {
        using var response = await Client.PostAsJsonAsync($"/api/calls/{callId}/{action}", new { agentId });
        return (response.StatusCode, response.IsSuccessStatusCode ? null : await response.ErrorCodeAsync());
    }

    public async Task HeartbeatAsync(string agentId)
    {
        using var response = await Client.PostAsync($"/api/agents/{agentId}/heartbeat", null);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    public async Task<JsonElement> GetAsync(string route)
    {
        using var response = await Client.GetAsync(route);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.JsonAsync();
    }

    public Task<JsonElement> MetricsAsync() => GetAsync("/api/metrics/snapshot");

    /// <summary>What SweeperHostedService does each tick (expiry, offline sweep, reaper), run by hand after moving the clock.</summary>
    public async Task TickAsync()
    {
        using var scope = Factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<SweeperService>().TickAsync();
    }

    public Task AssertInvariantsAsync(string campaignId) => InvariantChecker.AssertNoneAsync(World, campaignId);

    public void Dispose()
    {
        Client.Dispose();
        Factory.Dispose();
    }
}
