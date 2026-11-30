using System.Net;
using System.Text.Json;
using Dispatch.Domain;
using Dispatch.Integration.Tests.Api;
using Dispatch.Integration.Tests.Persistence;

namespace Dispatch.Integration.Tests.Scenarios;

/// <summary>
/// Scenario 4: the measurement points of docs/01-architecture.md section 7 are recorded per call, in order, and can be
/// aggregated into percentiles with plain SQL. The FakeClock moves 1 s between ring, ack and accept so the gaps are known.
/// </summary>
[Collection(PgCollection.Name)]
public sealed class LatencyScenario(PgFixture fixture)
{
    private static CancellationToken Timeout() => new CancellationTokenSource(TimeSpan.FromSeconds(30)).Token; // fail fast, never a wait

    [Fact]
    public async Task latency_points_t0_to_t7_exist_are_monotonic_and_feed_percentiles()
    {
        using var host = new ScenarioHost(fixture);
        var w = host.World;
        var ct = Timeout();
        var campaign = await w.CampaignAsync();
        var agent = (await w.AvailableAgentsAsync(campaign, 1))[0];

        // t3 and t7 are taken when the frame is written to the agent's SSE stream, so the agent must be connected
        using var stream = await host.Client.GetAsync($"/api/stream/agents/{agent}", HttpCompletionOption.ResponseHeadersRead, ct);
        var sse = new SseReader(await stream.Content.ReadAsStreamAsync(ct));
        Assert.Equal("snapshot", (await sse.NextAsync(ct)).Event);

        var callId = await host.RingAsync(campaign);
        await TestData.UntilAsync(async () => await CountAsync(w, callId, EventTypes.OfferSent) == 1, ct);
        w.Clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal((HttpStatusCode.NoContent, (string?)null), await host.CallActionAsync(callId, "ack", agent));
        w.Clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal((HttpStatusCode.OK, (string?)null), await host.CallActionAsync(callId, "accept", agent));
        await TestData.UntilAsync(async () => await CountAsync(w, callId, EventTypes.AssignedEmitted) == 1, ct);

        // t6 is call.assigned (written by the claim transaction) until claim.committed exists; see the skipped test below
        string[] points = [EventTypes.CallReceived, EventTypes.CallPersisted, EventTypes.OffersCreated, EventTypes.OfferSent,
                           EventTypes.OfferDelivered, EventTypes.AcceptReceived, EventTypes.CallAssigned, EventTypes.AssignedEmitted];
        var events = await w.Calls.GetEventsAsync(callId, default);
        var at = points.Select(p => Assert.Single(events, e => e.Type == p).At).ToArray();
        Assert.Equal(at.Order(), at); // monotonic t0 <= t1 <= ... <= t7
        Assert.Equal(TimeSpan.FromSeconds(1), at[4] - at[3]); // sent -> delivered
        Assert.Equal(TimeSpan.FromSeconds(2), at[6] - at[0]); // received -> assigned

        // queryable: the same SQL shape an operator would use for p50/p95/p99 over many calls
        var p95 = await w.ScalarAsync<double>(
            """
            select percentile_cont(0.95) within group (order by extract(epoch from (a.at - r.at)) * 1000)
              from call_events r join call_events a on a.call_id = r.call_id and a.type = 'call.assigned'
             where r.type = 'call.received' and r.call_id = @callId
            """,
            new { callId });
        Assert.Equal(2000, p95);
        Assert.Equal(2000, (await host.GetAsync($"/api/calls/{callId}")).GetProperty("assignmentMs").GetDouble());
        Assert.Equal(JsonValueKind.Number, (await host.MetricsAsync()).GetProperty("p95AssignmentMs").ValueKind);
        await host.AssertInvariantsAsync(campaign);
    }

    // Failing test attached to the report (## Requests): the accept never writes t6 claim.committed (docs/01-architecture.md section 7).
    [Fact(Skip = "WP7 request R1: claim.committed (t6) is never written; un-skip when PgCallRepository/AcceptOffer records it")]
    public async Task claim_committed_t6_is_recorded_after_the_claim()
    {
        using var host = new ScenarioHost(fixture);
        var campaign = await host.World.CampaignAsync();
        var agent = (await host.World.AvailableAgentsAsync(campaign, 1))[0];
        var callId = await host.RingAsync(campaign);

        Assert.Equal((HttpStatusCode.OK, (string?)null), await host.CallActionAsync(callId, "accept", agent));

        Assert.Equal(1L, await CountAsync(host.World, callId, EventTypes.ClaimCommitted));
    }

    private static Task<long> CountAsync(World w, Guid callId, string type) =>
        w.ScalarAsync<long>("select count(*) from call_events where call_id = @callId and type = @type", new { callId, type });
}
