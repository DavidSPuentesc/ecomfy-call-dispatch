using System.Net;
using Dispatch.Application;
using Dispatch.Integration.Tests.Persistence;

namespace Dispatch.Integration.Tests.Scenarios;

/// <summary>Scenario 3: an agent's connection dies before or right after accepting. Time moves only through the FakeClock.</summary>
[Collection(PgCollection.Name)]
public sealed class DisconnectScenario(PgFixture fixture)
{
    private static readonly TimeSpan JustPastTtl = World.Options.HeartbeatTtl + TimeSpan.FromSeconds(1); // 16 s; the ring lasts 30 s

    [Fact]
    public async Task agent_disconnect_before_accept_offer_expires_and_others_can_win()
    {
        using var host = new ScenarioHost(fixture);
        var w = host.World;
        var campaign = await w.CampaignAsync();
        var agents = await w.AvailableAgentsAsync(campaign, 2);
        var (gone, alive) = (agents[0], agents[1]);
        var callId = await host.RingAsync(campaign);

        w.Clock.Advance(JustPastTtl); // "gone" stops sending heartbeats, "alive" keeps going
        await host.HeartbeatAsync(alive);
        await host.TickAsync();

        Assert.Equal("OFFLINE", await w.ScalarAsync<string>("select status from agents where id = @gone", new { gone }));
        Assert.Equal("EXPIRED", await w.ScalarAsync<string>("select status from call_offers where call_id = @callId and agent_id = @gone", new { callId, gone }));
        Assert.Equal("RINGING", await w.ScalarAsync<string>("select status from calls where id = @callId", new { callId }));

        Assert.Equal((HttpStatusCode.Conflict, ErrorCodes.AgentNotAvailable), await host.CallActionAsync(callId, "accept", gone)); // a late click
        Assert.Equal((HttpStatusCode.OK, (string?)null), await host.CallActionAsync(callId, "accept", alive));
        await w.AssertSingleWinnerAsync(callId, alive);
        await host.AssertInvariantsAsync(campaign);
    }

    [Fact]
    public async Task disconnect_after_accept_keeps_assignment_and_marks_agent_stale()
    {
        using var host = new ScenarioHost(fixture);
        var w = host.World;
        var campaign = await w.CampaignAsync();
        var agent = (await w.AvailableAgentsAsync(campaign, 1))[0];
        var callId = await host.RingAsync(campaign);
        Assert.Equal((HttpStatusCode.OK, (string?)null), await host.CallActionAsync(callId, "accept", agent));
        var staleBefore = (await host.MetricsAsync()).GetProperty("staleAgents").GetInt32();

        // past the heartbeat TTL: the call is kept (the conversation may still be going on), the agent is only flagged
        w.Clock.Advance(JustPastTtl);
        await host.TickAsync();

        var call = await host.GetAsync($"/api/calls/{callId}");
        Assert.Equal("ASSIGNED", call.GetProperty("status").GetString());
        Assert.Equal(agent, call.GetProperty("assignedAgentId").GetString());
        Assert.Equal(callId, await w.ScalarAsync<Guid>("select current_call_id from agents where id = @agent and status = 'BUSY'", new { agent }));
        Assert.Equal(staleBefore + 1, (await host.MetricsAsync()).GetProperty("staleAgents").GetInt32());
        await host.AssertInvariantsAsync(campaign);

        // past the grace period (counted from last_seen_at) the reaper closes the call as FAILED and frees the agent
        w.Clock.Advance(World.Options.AssignedGrace - JustPastTtl + TimeSpan.FromSeconds(1));
        await host.TickAsync();

        call = await host.GetAsync($"/api/calls/{callId}");
        Assert.Equal("FAILED", call.GetProperty("status").GetString());
        Assert.Equal("agent_lost", call.GetProperty("endReason").GetString());
        Assert.Equal("OFFLINE", await w.ScalarAsync<string>("select status from agents where id = @agent and current_call_id is null", new { agent }));
        Assert.Equal(staleBefore, (await host.MetricsAsync()).GetProperty("staleAgents").GetInt32());
        await host.AssertInvariantsAsync(campaign);
    }
}
