using Dapper;
using Dispatch.Application;
using Dispatch.Domain;
using Npgsql;

namespace Dispatch.Integration.Tests.Persistence;

/// <summary>
/// Forced interleavings (docs/03-test-plan.md, "Carreras de locks"). A control connection holds a row lock, the operations
/// queue behind it in a known order (proved with pg_stat_activity), then the lock is released. No sleeps.
/// </summary>
[Collection(PgCollection.Name)]
public sealed class LockOrderTests(PgFixture fixture)
{
    private sealed class Holder(NpgsqlConnection conn, NpgsqlTransaction tx) : IAsyncDisposable
    {
        public NpgsqlConnection Connection => conn;

        public static async Task<Holder> LockAsync(PgFixture fixture, string sql, object args)
        {
            var conn = await fixture.OpenControlAsync();
            var tx = await conn.BeginTransactionAsync();
            await conn.ExecuteAsync(sql, args, tx);
            return new Holder(conn, tx);
        }

        public Task ReleaseAsync() => tx.CommitAsync();

        public async ValueTask DisposeAsync()
        {
            await tx.DisposeAsync();
            await conn.DisposeAsync();
        }
    }

    private static Task<Holder> LockCallAsync(PgFixture f, Guid callId) =>
        Holder.LockAsync(f, "select id from calls where id = @callId for update", new { callId });

    private static Task<Holder> LockAgentAsync(PgFixture f, string agentId) =>
        Holder.LockAsync(f, "select id from agents where id = @agentId for update", new { agentId });

    [Fact]
    public async Task accept_waiting_on_lock_rechecks_expiry_with_fresh_clock()
    {
        var w = fixture.NewWorld();
        var campaign = await w.CampaignAsync();
        var agent = (await w.AvailableAgentsAsync(campaign, 1))[0];
        var call = await w.RingAsync(campaign);

        await using var holder = await LockAgentAsync(fixture, agent);
        var accept = w.AcceptAsync(call.CallId, agent); // arrives in time...
        await Concurrency.WaitForLockWaitersAsync(holder.Connection, 1);
        w.Clock.Advance(World.Options.RingTimeout + TimeSpan.FromSeconds(1)); // ...but decides after the ring expired
        await holder.ReleaseAsync();

        Assert.Equal(ErrorCodes.CallExpired, (await accept).Error?.Code);
    }

    [Fact]
    public async Task late_offer_waits_on_a_call_being_ended_and_skips_it()
    {
        var w = fixture.NewWorld();
        var campaign = await w.CampaignAsync();
        var agents = await w.AvailableAgentsAsync(campaign, 2);
        var x = await w.RingAsync(campaign);
        World.Ok(await w.AcceptAsync(x.CallId, agents[0]));
        var y = await w.RingAsync(campaign);

        // the holder plays a hangup that already locked Y; freeing A must wait for it, then see Y is no longer ringing
        await using var holder = await Holder.LockAsync(fixture,
            "update calls set status = 'ABANDONED', end_reason = 'caller_hangup', ended_at = ringing_at where id = @y", new { y = y.CallId });
        var complete = w.Calls.CompleteAsync(new(x.CallId, agents[0]), default);
        await Concurrency.WaitForLockWaitersAsync(holder.Connection, 1);
        await holder.ReleaseAsync();

        Assert.Empty(World.Ok(await complete).LateOffers!);
        Assert.Equal(0L, await w.ScalarAsync<long>("select count(*) from call_offers where call_id = @id and agent_id = @a",
            new { id = y.CallId, a = agents[0] }));
    }

    [Fact]
    public async Task hangup_races_accept_exactly_one_outcome()
    {
        // order 1: hangup locks the call first -> ABANDONED, the accept gets CALL_EXPIRED
        {
            var w = fixture.NewWorld();
            var campaign = await w.CampaignAsync();
            var agent = (await w.AvailableAgentsAsync(campaign, 1))[0];
            var call = await w.RingAsync(campaign);
            var providerCallId = await w.ScalarAsync<string>("select provider_call_id from calls where id = @id", new { id = call.CallId });

            await using var holder = await LockCallAsync(fixture, call.CallId);
            var hangup = w.Calls.HangupAsync(new("simulated", providerCallId, null), default);
            await Concurrency.WaitForLockWaitersAsync(holder.Connection, 1);
            var accept = w.AcceptAsync(call.CallId, agent);
            await Concurrency.WaitForLockWaitersAsync(holder.Connection, 2);
            await holder.ReleaseAsync();

            Assert.Equal(CallStatus.ABANDONED, World.Ok(await hangup).Status);
            Assert.Equal(ErrorCodes.CallExpired, (await accept).Error?.Code);
            Assert.Equal("AVAILABLE", await w.ScalarAsync<string>("select status from agents where id = @agent and current_call_id is null", new { agent }));
        }

        // order 2: accept locks the call first -> ASSIGNED, then the hangup completes it and frees the agent
        {
            var w = fixture.NewWorld();
            var campaign = await w.CampaignAsync();
            var agent = (await w.AvailableAgentsAsync(campaign, 1))[0];
            var call = await w.RingAsync(campaign);
            var providerCallId = await w.ScalarAsync<string>("select provider_call_id from calls where id = @id", new { id = call.CallId });

            await using var holder = await LockCallAsync(fixture, call.CallId);
            var accept = w.AcceptAsync(call.CallId, agent);
            await Concurrency.WaitForLockWaitersAsync(holder.Connection, 1);
            var hangup = w.Calls.HangupAsync(new("simulated", providerCallId, null), default);
            await Concurrency.WaitForLockWaitersAsync(holder.Connection, 2);
            await holder.ReleaseAsync();

            World.Ok(await accept);
            var ended = World.Ok(await hangup);
            Assert.Equal(CallStatus.COMPLETED, ended.Status);
            Assert.Equal("caller_hangup", await w.ScalarAsync<string>("select end_reason from calls where id = @id", new { id = call.CallId }));
            Assert.Equal("AVAILABLE", await w.ScalarAsync<string>("select status from agents where id = @agent and current_call_id is null", new { agent }));
        }
    }

    [Fact]
    public async Task crossed_accepts_on_two_calls_finish_without_deadlock()
    {
        for (var i = 0; i < 50; i++)
        {
            var w = fixture.NewWorld();
            var campaign = await w.CampaignAsync();
            var agents = await w.AvailableAgentsAsync(campaign, 2);
            var x = await w.RingAsync(campaign); // both calls ring both agents: offers are crossed
            var y = await w.RingAsync(campaign);

            var results = await Concurrency.RaceAsync<Result<AcceptOfferResult>>(
                [() => w.AcceptAsync(x.CallId, agents[0]), () => w.AcceptAsync(y.CallId, agents[1])]);

            Assert.All(results, r => Assert.True(r.IsSuccess, r.Error?.ToString()));
            Assert.Equal(0, w.Db.TransactionRetries); // a deadlock would have been retried silently
        }
    }

    [Fact]
    public async Task receive_call_never_offers_to_agent_that_went_busy_or_offline()
    {
        // order 1: the agent goes OFFLINE first (uncommitted); ReceiveCall's FOR SHARE waits, re-checks, skips it
        {
            var w = fixture.NewWorld();
            var campaign = await w.CampaignAsync();
            var agents = await w.AvailableAgentsAsync(campaign, 2);

            await using var holder = await Holder.LockAsync(fixture, "update agents set status = 'OFFLINE' where id = @id", new { id = agents[0] });
            var receive = w.RingAsync(campaign);
            await Concurrency.WaitForLockWaitersAsync(holder.Connection, 1);
            await holder.ReleaseAsync();

            Assert.Equal([agents[1]], (await receive).OfferedAgentIds);
        }

        // order 2: the offer exists first; going OFFLINE afterwards expires it in the same transaction
        {
            var w = fixture.NewWorld();
            var campaign = await w.CampaignAsync();
            var agents = await w.AvailableAgentsAsync(campaign, 2);
            var call = await w.RingAsync(campaign);

            var change = World.Ok(await w.Agents.SetStatusAsync(new(agents[0], AgentStatus.OFFLINE), default));

            Assert.Equal([call.CallId], change.ExpiredOfferCallIds);
            Assert.Equal(ErrorCodes.AgentNotAvailable, (await w.AcceptAsync(call.CallId, agents[0])).Error?.Code);
            World.Ok(await w.AcceptAsync(call.CallId, agents[1]));
        }
    }

    [Fact]
    public async Task heartbeat_vs_reaper_both_orders()
    {
        // order 1: heartbeat first -> the reaper re-checks presence under the agent lock and leaves the call alone
        {
            var (w, agent, callId) = await AssignedAndSilentAsync();
            await using var holder = await LockAgentAsync(fixture, agent);
            var heartbeat = w.Agents.HeartbeatAsync(new(agent), default);
            await Concurrency.WaitForLockWaitersAsync(holder.Connection, 1);
            var reap = w.Agents.ReapStaleAssignedAsync(default);
            await Concurrency.WaitForLockWaitersAsync(holder.Connection, 2);
            await holder.ReleaseAsync();

            World.Ok(await heartbeat);
            Assert.DoesNotContain(await reap, r => r.CallId == callId);
            Assert.Equal("ASSIGNED", await w.ScalarAsync<string>("select status from calls where id = @callId", new { callId }));
        }

        // order 2: reaper first -> call FAILED, agent OFFLINE; the late heartbeat only refreshes presence
        {
            var (w, agent, callId) = await AssignedAndSilentAsync();
            await using var holder = await LockAgentAsync(fixture, agent);
            var reap = w.Agents.ReapStaleAssignedAsync(default);
            await Concurrency.WaitForLockWaitersAsync(holder.Connection, 1);
            var heartbeat = w.Agents.HeartbeatAsync(new(agent), default);
            await Concurrency.WaitForLockWaitersAsync(holder.Connection, 2);
            await holder.ReleaseAsync();

            Assert.Contains(await reap, r => r.CallId == callId);
            World.Ok(await heartbeat);
            Assert.Equal("FAILED", await w.ScalarAsync<string>("select status from calls where id = @callId", new { callId }));
            Assert.Equal("OFFLINE", await w.ScalarAsync<string>("select status from agents where id = @agent and current_call_id is null", new { agent }));
        }
    }

    // The three races below once deadlocked (FK KEY SHARE vs FOR UPDATE). The retry would hide it, so they assert zero retries.

    [Fact]
    public async Task expiry_sweep_races_reject_without_deadlock()
    {
        for (var i = 0; i < 50; i++)
        {
            var w = fixture.NewWorld();
            var campaign = await w.CampaignAsync();
            var agents = await w.AvailableAgentsAsync(campaign, 2);
            var call = await w.RingAsync(campaign);
            w.Clock.Advance(World.Options.RingTimeout);

            var results = await Concurrency.RaceAsync<object>(
                [async () => await w.Calls.ExpireRingingAsync(default), async () => await w.Calls.RejectOfferAsync(new(call.CallId, agents[0]), default)]);

            var reject = (Result<RejectOfferResult>)results[1];
            Assert.True(reject.IsSuccess || reject.Error!.Code == ErrorCodes.OfferNotPending, reject.Error?.ToString());
            Assert.Equal(0, w.Db.TransactionRetries);
        }
    }

    [Fact]
    public async Task expiry_sweep_races_accept_on_other_call_without_deadlock()
    {
        for (var i = 0; i < 50; i++)
        {
            var w = fixture.NewWorld();
            var campaign = await w.CampaignAsync();
            var agent = (await w.AvailableAgentsAsync(campaign, 1))[0];
            var old = await w.RingAsync(campaign);
            w.Clock.Advance(TimeSpan.FromSeconds(20));
            World.Ok(await w.Agents.HeartbeatAsync(new(agent), default)); // still alive (TTL is 15 s)
            var live = await w.RingAsync(campaign);
            w.Clock.Advance(TimeSpan.FromSeconds(10)); // old expired, live still ringing
            World.Ok(await w.Agents.HeartbeatAsync(new(agent), default));

            var results = await Concurrency.RaceAsync<object>(
                [async () => await w.Calls.ExpireRingingAsync(default), async () => await w.AcceptAsync(live.CallId, agent)]);

            World.Ok((Result<AcceptOfferResult>)results[1]);
            Assert.Equal(0L, await w.ScalarAsync<long>("select count(*) from call_offers where call_id = @id and status = 'PENDING'", new { id = old.CallId }));
            Assert.Equal(0, w.Db.TransactionRetries);
        }
    }

    [Fact]
    public async Task reject_races_accept_by_same_agent_without_deadlock()
    {
        for (var i = 0; i < 50; i++)
        {
            var w = fixture.NewWorld();
            var campaign = await w.CampaignAsync();
            var agent = (await w.AvailableAgentsAsync(campaign, 1))[0];
            var c1 = await w.RingAsync(campaign);
            var c2 = await w.RingAsync(campaign);

            var results = await Concurrency.RaceAsync<object>(
                [async () => await w.Calls.RejectOfferAsync(new(c1.CallId, agent), default), async () => await w.AcceptAsync(c2.CallId, agent)]);

            World.Ok((Result<AcceptOfferResult>)results[1]);
            var reject = (Result<RejectOfferResult>)results[0];
            Assert.True(reject.IsSuccess || reject.Error!.Code == ErrorCodes.OfferNotPending, reject.Error?.ToString());
            Assert.Equal(0, w.Db.TransactionRetries);
        }
    }

    [Fact]
    public async Task reaper_fails_call_of_silent_agent_after_grace()
    {
        var (w, agent, callId) = await AssignedAndSilentAsync();

        var reaped = Assert.Single(await w.Agents.ReapStaleAssignedAsync(default));

        Assert.Equal((callId, agent), (reaped.CallId, reaped.AgentId));
        Assert.Equal("FAILED", await w.ScalarAsync<string>("select status from calls where id = @callId", new { callId }));
    }

    private async Task<(World, string Agent, Guid CallId)> AssignedAndSilentAsync()
    {
        var w = fixture.NewWorld();
        var campaign = await w.CampaignAsync();
        var agent = (await w.AvailableAgentsAsync(campaign, 1))[0];
        var call = await w.RingAsync(campaign);
        World.Ok(await w.AcceptAsync(call.CallId, agent));
        w.Clock.Advance(World.Options.AssignedGrace + TimeSpan.FromSeconds(1));
        return (w, agent, call.CallId);
    }
}
