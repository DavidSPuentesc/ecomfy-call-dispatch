using Dispatch.Application;
using Dispatch.Domain;

namespace Dispatch.Integration.Tests.Persistence;

/// <summary>An agent that becomes AVAILABLE joins the ring-all of eligible calls that are still ringing.</summary>
[Collection(PgCollection.Name)]
public sealed class LateOfferTests(PgFixture fixture)
{
    /// <summary>A busy on X, B free; Y rings only to B. Returns (A, B, X, Y).</summary>
    private static async Task<(string A, string B, Guid X, Guid Y)> BusyAgentWhileYRingsAsync(World w)
    {
        var campaign = await w.CampaignAsync();
        var agents = await w.AvailableAgentsAsync(campaign, 2);
        var x = await w.RingAsync(campaign);
        World.Ok(await w.AcceptAsync(x.CallId, agents[0]));
        var y = await w.RingAsync(campaign);
        Assert.Equal([agents[1]], y.OfferedAgentIds);
        return (agents[0], agents[1], x.CallId, y.CallId);
    }

    private static Task<long> PendingAsync(World w, Guid callId, string agentId) =>
        w.ScalarAsync<long>("select count(*) from call_offers where call_id = @callId and agent_id = @agentId and status = 'PENDING'", new { callId, agentId });

    [Fact]
    public async Task agent_freed_by_complete_is_offered_calls_still_ringing_and_can_win_them()
    {
        var w = fixture.NewWorld();
        var (a, b, x, y) = await BusyAgentWhileYRingsAsync(w);
        var expiresBefore = await w.ScalarAsync<DateTime>("select ring_expires_at from calls where id = @y", new { y });

        w.Clock.Advance(TimeSpan.FromSeconds(10));
        var ended = World.Ok(await w.Calls.CompleteAsync(new(x, a), default));

        var offer = Assert.Single(ended.LateOffers!);
        Assert.Equal(y, offer.CallId);
        Assert.Equal(1L, await PendingAsync(w, y, a));
        // the call keeps its original deadline: joining late does not extend the ring
        Assert.Equal(expiresBefore, await w.ScalarAsync<DateTime>("select ring_expires_at from calls where id = @y", new { y }));

        var won = World.Ok(await w.AcceptAsync(y, a));
        Assert.Equal([b], won.LoserAgentIds);
        await w.AssertSingleWinnerAsync(y, a);
    }

    [Fact]
    public async Task offer_cancelled_because_the_agent_won_another_call_rings_again_when_it_is_free()
    {
        // the dashboard burst: every agent is offered every call, so winning X cancels the agent's offer on Y
        var w = fixture.NewWorld();
        var campaign = await w.CampaignAsync();
        var a = (await w.AvailableAgentsAsync(campaign, 1))[0];
        var x = await w.RingAsync(campaign);
        var y = await w.RingAsync(campaign);
        World.Ok(await w.AcceptAsync(x.CallId, a));
        Assert.Equal("CANCELLED", await w.ScalarAsync<string>("select status from call_offers where call_id = @id", new { id = y.CallId }));

        var ended = World.Ok(await w.Calls.CompleteAsync(new(x.CallId, a), default));

        Assert.Equal(y.CallId, Assert.Single(ended.LateOffers!).CallId);
        World.Ok(await w.AcceptAsync(y.CallId, a));
        await w.AssertSingleWinnerAsync(y.CallId, a);
    }

    [Fact]
    public async Task caller_hangup_after_assignment_also_reoffers_the_freed_agent()
    {
        var w = fixture.NewWorld();
        var (a, _, x, y) = await BusyAgentWhileYRingsAsync(w);
        var providerCallId = await w.ScalarAsync<string>("select provider_call_id from calls where id = @x", new { x });

        var ended = World.Ok(await w.Calls.HangupAsync(new("simulated", providerCallId, null), default));

        Assert.Equal(CallStatus.COMPLETED, ended.Status);
        Assert.Equal(y, Assert.Single(ended.LateOffers!).CallId);
    }

    [Fact]
    public async Task agent_set_available_is_offered_calls_still_ringing()
    {
        var w = fixture.NewWorld();
        var campaign = await w.CampaignAsync();
        var ringing = (await w.AvailableAgentsAsync(campaign, 1))[0];
        var y = await w.RingAsync(campaign);
        var late = (await w.AvailableAgentsAsync(campaign, 1))[0];

        Assert.Equal(1L, await PendingAsync(w, y.CallId, late));
        Assert.Equal(1L, await PendingAsync(w, y.CallId, ringing));
    }

    [Fact]
    public async Task no_late_offer_for_expired_other_product_or_already_rejected_calls()
    {
        var w = fixture.NewWorld();
        var (a, b, x, y) = await BusyAgentWhileYRingsAsync(w);
        World.Ok(await w.Calls.RejectOfferAsync(new(y, b), default));
        World.Ok(await w.Agents.SetStatusAsync(new(b, AgentStatus.OFFLINE), default));
        var bAgain = World.Ok(await w.Agents.SetStatusAsync(new(b, AgentStatus.AVAILABLE), default));
        Assert.Empty(bAgain.LateOffers!); // rejected once: never re-offered (and no unique-key error)

        w.Clock.Advance(World.Options.RingTimeout); // Y's deadline passed but the expiry sweep has not run yet
        var ended = World.Ok(await w.Calls.CompleteAsync(new(x, a), default));
        Assert.Empty(ended.LateOffers!);
        Assert.Equal(0L, await PendingAsync(w, y, a));
    }

    [Fact]
    public async Task accept_after_late_offer_cancels_it()
    {
        var w = fixture.NewWorld();
        var (a, b, x, y) = await BusyAgentWhileYRingsAsync(w);
        World.Ok(await w.Calls.CompleteAsync(new(x, a), default));

        var won = World.Ok(await w.AcceptAsync(y, b));

        Assert.Equal([a], won.LoserAgentIds);
        await w.AssertSingleWinnerAsync(y, b);
    }

    [Fact]
    public async Task freeing_agent_races_accept_and_hangup_without_orphan_offers()
    {
        for (var i = 0; i < 100; i++)
        {
            var w = fixture.NewWorld();
            var (a, b, x, y) = await BusyAgentWhileYRingsAsync(w);
            var yProvider = await w.ScalarAsync<string>("select provider_call_id from calls where id = @y", new { y });

            // a third of the rounds race the caller hanging up Y instead of B accepting it
            Func<Task<object>> other = i % 3 == 0
                ? async () => await w.Calls.HangupAsync(new("simulated", yProvider, null), default)
                : async () => await w.AcceptAsync(y, b);
            await Concurrency.RaceAsync<object>([async () => await w.Calls.CompleteAsync(new(x, a), default), other]);

            // whoever went first, no PENDING offer survives on a call that stopped ringing, and A is free
            Assert.Equal(0L, await w.ScalarAsync<long>(
                "select count(*) from call_offers o join calls c on c.id = o.call_id where o.call_id = @y and o.status = 'PENDING' and c.status <> 'RINGING'",
                new { y }));
            Assert.Equal("AVAILABLE", await w.ScalarAsync<string>("select status from agents where id = @a", new { a }));
            Assert.True(await w.ScalarAsync<long>("select count(*) from call_offers where call_id = @y and status = 'ACCEPTED'", new { y }) <= 1);
        }
    }
}
