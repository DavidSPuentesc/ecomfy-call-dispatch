using System.Net;
using System.Text;
using Dispatch.Application;
using Dispatch.Domain;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Dispatch.Integration.Tests.Api;

public sealed class SseStreamTests
{
    private static readonly Guid CallId = Guid.Parse("44444444-4444-4444-4444-444444444444");

    // Safety net only: a broken stream fails the test instead of hanging it. Nothing waits on time.
    private static CancellationToken Timeout() => new CancellationTokenSource(TimeSpan.FromSeconds(30)).Token;

    private static async Task<(HttpResponseMessage Response, SseReader Reader)> OpenAsync(HttpClient client, string url, CancellationToken ct)
    {
        var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        return (response, new SseReader(await response.Content.ReadAsStreamAsync(ct)));
    }

    [Fact]
    public async Task dashboard_stream_sends_snapshot_first_then_live_events()
    {
        using var f = new ApiFactory();
        f.Calls.CallList.Add(TestData.Call(CallId));
        f.Agents.AgentList.Add(TestData.Agent("AGT-1"));
        var ct = Timeout();

        var (response, sse) = await OpenAsync(f.CreateClient(), "/api/stream/dashboard", ct);
        using var _ = response;

        Assert.Equal("text/event-stream", response.Content.Headers.ContentType?.MediaType);
        var snapshot = await sse.NextAsync(ct);
        Assert.Equal("snapshot", snapshot.Event);
        Assert.Equal(CallId, snapshot.Data.GetProperty("calls")[0].GetProperty("id").GetGuid());
        Assert.Equal("AGT-1", snapshot.Data.GetProperty("agents")[0].GetProperty("id").GetString());
        Assert.Equal(0, snapshot.Data.GetProperty("metrics").GetProperty("incoming").GetInt32());

        f.Hub.Publish(new DomainEvent(EventTypes.CallRinging, CallId, null, f.Clock.UtcNow, TestData.Call(CallId)));
        var ringing = await sse.NextAsync(ct);
        Assert.Equal("call.ringing", ringing.Event);
        Assert.Equal("RINGING", ringing.Data.GetProperty("status").GetString());
    }

    /// <summary>
    /// Scenario 1 over real SSE clients. Until WP2/WP3 merge, the accept use case is a first-wins stub;
    /// after integration the orchestrator reruns this with the real AcceptOffer + Postgres.
    /// </summary>
    [Fact]
    public async Task sse_three_agent_clients_accept_one_gets_assigned_two_get_taken()
    {
        using var f = new ApiFactory();
        string[] agents = ["AGT-1", "AGT-2", "AGT-3"];
        foreach (var id in agents) f.Agents.AgentList.Add(TestData.Agent(id));
        var ct = Timeout();

        var winner = 0;
        f.UseCases.On<AcceptOfferCommand, AcceptOfferResult>(c =>
        {
            if (Interlocked.CompareExchange(ref winner, 1, 0) != 0) return Result<AcceptOfferResult>.Fail(ErrorCodes.AlreadyTaken, "taken");
            var losers = agents.Where(a => a != c.AgentId).ToList();
            f.Hub.Publish(new DomainEvent(EventTypes.CallAssigned, c.CallId, c.AgentId, f.Clock.UtcNow,
                new { c.CallId, c.AgentId, AssignedAt = f.Clock.UtcNow }));
            foreach (var loser in losers)
                f.Hub.Publish(new DomainEvent(EventTypes.CallTaken, c.CallId, loser, f.Clock.UtcNow, new { c.CallId, WinnerAgentId = c.AgentId }));
            return Result<AcceptOfferResult>.Ok(new AcceptOfferResult(c.CallId, c.AgentId, CallStatus.ASSIGNED, f.Clock.UtcNow, losers, []));
        });

        var client = f.CreateClient();
        var streams = new Dictionary<string, SseReader>();
        var responses = new List<HttpResponseMessage>();
        foreach (var id in agents)
        {
            var (response, sse) = await OpenAsync(client, $"/api/stream/agents/{id}", ct);
            responses.Add(response);
            Assert.Equal("snapshot", (await sse.NextAsync(ct)).Event); // subscribed from here on
            streams[id] = sse;
        }

        foreach (var id in agents)
            f.Hub.Publish(new DomainEvent(EventTypes.OfferCreated, CallId, id, f.Clock.UtcNow,
                new OfferNotice(CallId, "HEALTH_INSURANCE", "MEDICARE", "+13055550123", f.Clock.UtcNow.AddSeconds(30))));
        foreach (var id in agents)
        {
            var offer = await streams[id].NextAsync(ct);
            Assert.Equal("offer.created", offer.Event);
            Assert.Equal(CallId, offer.Data.GetProperty("callId").GetGuid());
        }

        // All three accept at once (barrier: none starts before all are ready).
        using var barrier = new Barrier(agents.Length);
        var accepts = agents.Select(id => Task.Run(async () =>
        {
            barrier.SignalAndWait(ct);
            using var body = new StringContent($$"""{ "agentId": "{{id}}" }""", Encoding.UTF8, "application/json");
            var response = await client.PostAsync($"/api/calls/{CallId}/accept", body, ct);
            return (id, response.StatusCode, Code: response.StatusCode == HttpStatusCode.OK ? null : await response.ErrorCodeAsync());
        }, ct)).ToList();
        var results = await Task.WhenAll(accepts);

        var won = Assert.Single(results, r => r.StatusCode == HttpStatusCode.OK);
        Assert.All(results.Where(r => r != won), r =>
        {
            Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
            Assert.Equal(ErrorCodes.AlreadyTaken, r.Code);
        });

        var assigned = await streams[won.id].NextAsync(ct);
        Assert.Equal("call.assigned", assigned.Event);
        Assert.Equal(won.id, assigned.Data.GetProperty("agentId").GetString());
        foreach (var loser in agents.Where(a => a != won.id))
        {
            var taken = await streams[loser].NextAsync(ct);
            Assert.Equal("call.taken", taken.Event);
            Assert.Equal(won.id, taken.Data.GetProperty("winnerAgentId").GetString());
        }

        // t3 for each agent and t7 for the winner, recorded when written to the stream.
        Assert.Equal(3, f.Calls.Appended.Count(e => e.Type == EventTypes.OfferSent));
        Assert.Equal(won.id, Assert.Single(f.Calls.Appended, e => e.Type == EventTypes.AssignedEmitted).AgentId);
        foreach (var r in responses) r.Dispose();
    }

    [Fact]
    public void demo_claim_delay_cannot_be_enabled_in_production()
    {
        using var f = new ApiFactory().WithWebHostBuilder(b => b
            .UseEnvironment("Production")
            .UseSetting("Dispatch:Demo:ArtificialClaimDelayMs", "250"));

        var error = Assert.Throws<InvalidOperationException>(() => f.CreateClient());
        Assert.Contains("ArtificialClaimDelayMs", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void production_starts_when_demo_delay_is_zero()
    {
        using var f = new ApiFactory().WithWebHostBuilder(b => b.UseEnvironment("Production"));

        using var client = f.CreateClient();
    }
}
