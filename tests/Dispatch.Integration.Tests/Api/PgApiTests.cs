using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dispatch.Application;
using Dispatch.Domain;
using Dispatch.Integration.Tests.Persistence;
using Dispatch.Tests.Support;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Npgsql;

namespace Dispatch.Integration.Tests.Api;

/// <summary>
/// The full stack as Program.cs wires it (real use cases, Postgres repositories, SseHub) on the shared Testcontainers
/// Postgres. Only the clock is fake and the timer loops are removed; tests run SweeperService by hand.
/// </summary>
public sealed class PgApiFactory(PgFixture fixture, FakeClock clock) : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder) =>
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<NpgsqlDataSource>();
            services.AddSingleton(fixture.DataSource); // already migrated by the fixture; the container owns disposal
            services.RemoveAll<IClock>();
            services.AddSingleton<IClock>(clock);
            var loops = services.Where(d => d.ServiceType == typeof(IHostedService)
                && d.ImplementationType?.Namespace?.StartsWith("Dispatch", StringComparison.Ordinal) == true).ToList();
            foreach (var loop in loops) services.Remove(loop);
        });
}

[Collection(PgCollection.Name)]
public sealed class PgApiTests(PgFixture fixture)
{
    private const string Webhook = "/api/webhooks/telephony/simulated";

    // Safety net only: a broken stream fails the test instead of hanging it. Nothing waits on time.
    private static CancellationToken Timeout() => new CancellationTokenSource(TimeSpan.FromSeconds(30)).Token;

    private static string NewId(string prefix) => $"{prefix}-{Guid.NewGuid():N}"[..(prefix.Length + 13)];

    private static async Task<string[]> SeedAsync(HttpClient client, string campaignId, int agentCount)
    {
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync("/api/campaigns", new { id = campaignId, name = campaignId })).StatusCode);
        var ids = new string[agentCount];
        for (var i = 0; i < agentCount; i++)
        {
            ids[i] = NewId("AGT");
            var created = await client.PostAsJsonAsync("/api/agents",
                new { id = ids[i], name = $"Agent {i}", campaigns = new[] { campaignId }, products = new[] { World.Product } });
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            var available = await client.PatchAsJsonAsync($"/api/agents/{ids[i]}/status", new { status = "AVAILABLE" });
            Assert.Equal(HttpStatusCode.OK, available.StatusCode);
        }
        return ids;
    }

    private static async Task<(HttpResponseMessage Response, JsonElement Body)> IncomingAsync(HttpClient client, string campaignId, string providerCallId)
    {
        var response = await client.PostAsJsonAsync(Webhook, new
        {
            type = "call.incoming", providerCallId, from = "+13055550123", campaignId, product = World.Product,
        });
        return (response, await response.JsonAsync());
    }

    /// <summary>Scenario 1 end to end: three real SSE clients, three simultaneous HTTP accepts, the database picks one.</summary>
    [Fact]
    public async Task sse_three_agent_clients_accept_one_gets_assigned_two_get_taken()
    {
        var world = fixture.NewWorld();
        using var f = new PgApiFactory(fixture, world.Clock);
        var client = f.CreateClient();
        var ct = Timeout();
        var campaignId = NewId("CMP");
        var agents = await SeedAsync(client, campaignId, 3);

        var streams = new Dictionary<string, SseReader>();
        var responses = new List<HttpResponseMessage>();
        foreach (var id in agents)
        {
            var response = await client.GetAsync($"/api/stream/agents/{id}", HttpCompletionOption.ResponseHeadersRead, ct);
            responses.Add(response);
            var sse = new SseReader(await response.Content.ReadAsStreamAsync(ct));
            Assert.Equal("snapshot", (await sse.NextAsync(ct)).Event); // subscribed from here on
            streams[id] = sse;
        }

        var (ring, ringBody) = await IncomingAsync(client, campaignId, NewId("SIM"));
        Assert.Equal(HttpStatusCode.Created, ring.StatusCode);
        var callId = ringBody.GetProperty("callId").GetGuid();
        foreach (var id in agents)
        {
            var offer = await NextOfTypeAsync(streams[id], EventTypes.OfferCreated, ct);
            Assert.Equal(callId, offer.GetProperty("callId").GetGuid());
        }

        // All three accept at once (barrier: none starts before all are ready).
        using var barrier = new Barrier(agents.Length);
        var results = await Task.WhenAll(agents.Select(id => Task.Run(async () =>
        {
            barrier.SignalAndWait(ct);
            var response = await client.PostAsJsonAsync($"/api/calls/{callId}/accept", new { agentId = id }, ct);
            return (id, response.StatusCode, Code: response.StatusCode == HttpStatusCode.OK ? null : await response.ErrorCodeAsync());
        }, ct)));

        var won = Assert.Single(results, r => r.StatusCode == HttpStatusCode.OK);
        Assert.All(results.Where(r => r != won), r =>
        {
            Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
            Assert.Equal(ErrorCodes.AlreadyTaken, r.Code);
        });
        await world.AssertSingleWinnerAsync(callId, won.id);

        var assigned = await NextOfTypeAsync(streams[won.id], EventTypes.CallAssigned, ct);
        Assert.Equal(won.id, assigned.GetProperty("agentId").GetString());
        foreach (var loser in agents.Where(a => a != won.id))
        {
            var taken = await NextOfTypeAsync(streams[loser], EventTypes.CallTaken, ct);
            Assert.Equal(won.id, taken.GetProperty("winnerAgentId").GetString());
        }

        // t3 per agent and t7 for the winner land in call_events after the frame is flushed.
        await TestData.UntilAsync(async () =>
            await CountEventsAsync(world, callId, EventTypes.OfferSent) == 3 && await CountEventsAsync(world, callId, EventTypes.AssignedEmitted) == 1, ct);
        Assert.Equal(won.id, await world.ScalarAsync<string>(
            "select agent_id from call_events where call_id = @callId and type = @type", new { callId, type = EventTypes.AssignedEmitted }));
        foreach (var r in responses) r.Dispose();
    }

    /// <summary>Webhook idempotency, accept, complete and the read routes, all against Postgres.</summary>
    [Fact]
    public async Task webhook_duplicate_then_accept_then_complete_frees_the_agent()
    {
        var world = fixture.NewWorld();
        using var f = new PgApiFactory(fixture, world.Clock);
        var client = f.CreateClient();
        var campaignId = NewId("CMP");
        var agent = (await SeedAsync(client, campaignId, 1))[0];
        var providerCallId = NewId("SIM");

        var (first, firstBody) = await IncomingAsync(client, campaignId, providerCallId);
        var (repeat, repeatBody) = await IncomingAsync(client, campaignId, providerCallId);
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, repeat.StatusCode);
        Assert.True(repeatBody.GetProperty("duplicate").GetBoolean());
        var callId = firstBody.GetProperty("callId").GetGuid();
        Assert.Equal(callId, repeatBody.GetProperty("callId").GetGuid());
        Assert.Equal(1L, await world.ScalarAsync<long>("select count(*) from calls where provider_call_id = @providerCallId", new { providerCallId }));

        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync($"/api/calls/{callId}/accept", new { agentId = agent })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync($"/api/calls/{callId}/complete", new { agentId = agent })).StatusCode);

        var call = await (await client.GetAsync($"/api/calls/{callId}")).JsonAsync();
        Assert.Equal("COMPLETED", call.GetProperty("status").GetString());
        var agentsJson = await (await client.GetAsync("/api/agents")).JsonAsync();
        var mine = agentsJson.EnumerateArray().Single(a => a.GetProperty("id").GetString() == agent);
        Assert.Equal("AVAILABLE", mine.GetProperty("status").GetString());
        var events = await (await client.GetAsync($"/api/calls/{callId}/events")).JsonAsync();
        Assert.Contains(events.EnumerateArray(), e => e.GetProperty("type").GetString() == EventTypes.CallAssigned);
    }

    /// <summary>Proves the DI wiring of SweeperService (what SweeperHostedService calls each tick) on the real stack.</summary>
    [Fact]
    public async Task sweeper_tick_expires_a_ringing_call_after_the_ring_timeout()
    {
        var world = fixture.NewWorld();
        using var f = new PgApiFactory(fixture, world.Clock);
        var client = f.CreateClient();
        var campaignId = NewId("CMP");
        await SeedAsync(client, campaignId, 1);
        var callId = (await IncomingAsync(client, campaignId, NewId("SIM"))).Body.GetProperty("callId").GetGuid();

        world.Clock.Advance(World.Options.RingTimeout + TimeSpan.FromSeconds(1));
        using (var scope = f.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<SweeperService>().TickAsync();

        var call = await (await client.GetAsync($"/api/calls/{callId}")).JsonAsync();
        Assert.Equal(nameof(CallStatus.UNANSWERED), call.GetProperty("status").GetString());
    }

    private static Task<long> CountEventsAsync(World world, Guid callId, string type) =>
        world.ScalarAsync<long>("select count(*) from call_events where call_id = @callId and type = @type", new { callId, type });

    /// <summary>Skips frames of other types (agent.status_changed, offer.cancelled) and returns the next one of this type.</summary>
    private static async Task<JsonElement> NextOfTypeAsync(SseReader sse, string type, CancellationToken ct)
    {
        while (true)
        {
            var frame = await sse.NextAsync(ct);
            if (frame.Event == type) return frame.Data;
        }
    }
}
