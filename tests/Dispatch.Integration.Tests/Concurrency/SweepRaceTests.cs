using Dapper;
using Dispatch.Application;
using Dispatch.Domain;
using Dispatch.Infrastructure.Postgres;
using Dispatch.Integration.Tests.Persistence;
using Dispatch.Integration.Tests.Scenarios;
using Dispatch.Tests.Support;
using Npgsql;

namespace Dispatch.Integration.Tests.Concurrency;

/// <summary>
/// The two sweep races left open by the WP2 audit, in both orders. A control connection holds the agent row; the two
/// operations queue behind it in a known order (proved with pg_blocking_pids), then the lock is released. No sleeps.
/// Both operations take the agent lock first (agent -> call -> offers), so a deadlock is impossible: zero retries.
/// </summary>
[Collection(PgCollection.Name)]
public sealed class SweepRaceTests(PgFixture fixture)
{
    [Fact]
    public async Task complete_races_reaper_exactly_one_end()
    {
        // order 1: the agent's complete gets the lock first -> COMPLETED, agent AVAILABLE; the reaper's CAS finds nothing
        {
            var (w, campaign, agent, callId) = await AssignedAndSilentAsync();
            await using var holder = await AgentLock.TakeAsync(fixture, agent);
            var complete = w.Calls.CompleteAsync(new(callId, agent), default);
            await Persistence.Concurrency.WaitForLockWaitersAsync(holder.Connection, 1);
            var reap = w.Agents.ReapStaleAssignedAsync(default);
            await Persistence.Concurrency.WaitForLockWaitersAsync(holder.Connection, 2);
            await holder.ReleaseAsync();

            Assert.True(World.Ok(await complete).Changed);
            Assert.DoesNotContain(await reap, r => r.CallId == callId);
            await AssertEndedOnceAsync(w, campaign, callId, agent, "COMPLETED", "AVAILABLE");
        }

        // order 2: the reaper gets the lock first -> FAILED, agent OFFLINE; the late complete is an idempotent no-op
        {
            var (w, campaign, agent, callId) = await AssignedAndSilentAsync();
            await using var holder = await AgentLock.TakeAsync(fixture, agent);
            var reap = w.Agents.ReapStaleAssignedAsync(default);
            await Persistence.Concurrency.WaitForLockWaitersAsync(holder.Connection, 1);
            var complete = w.Calls.CompleteAsync(new(callId, agent), default);
            await Persistence.Concurrency.WaitForLockWaitersAsync(holder.Connection, 2);
            await holder.ReleaseAsync();

            Assert.Contains(await reap, r => r.CallId == callId);
            var late = World.Ok(await complete);
            Assert.False(late.Changed);
            Assert.Equal(CallStatus.FAILED, late.Status);
            await AssertEndedOnceAsync(w, campaign, callId, agent, "FAILED", "OFFLINE");
        }
    }

    [Fact]
    public async Task offline_sweep_races_accept_both_orders()
    {
        // order 1: the accept gets the lock first -> ASSIGNED; the sweep re-checks under the lock, sees BUSY and skips
        {
            var (w, campaign, agent, other, callId, sweeper) = await FreshForAcceptStaleForSweepAsync();
            await using var holder = await AgentLock.TakeAsync(fixture, agent);
            var accept = w.AcceptAsync(callId, agent);
            await Persistence.Concurrency.WaitForLockWaitersAsync(holder.Connection, 1);
            var sweep = sweeper.MarkStaleAgentsOfflineAsync(default);
            await Persistence.Concurrency.WaitForLockWaitersAsync(holder.Connection, 2);
            await holder.ReleaseAsync();

            World.Ok(await accept);
            Assert.DoesNotContain(await sweep, c => c.AgentId == agent);
            await w.AssertSingleWinnerAsync(callId, agent);
            Assert.Equal("AVAILABLE", await w.ScalarAsync<string>("select status from agents where id = @other", new { other }));
            await AssertCleanAsync(w, campaign);
        }

        // order 2: the sweep gets the lock first -> OFFLINE and its offer EXPIRED; the accept re-reads the row and loses
        {
            var (w, campaign, agent, other, callId, sweeper) = await FreshForAcceptStaleForSweepAsync();
            await using var holder = await AgentLock.TakeAsync(fixture, agent);
            var sweep = sweeper.MarkStaleAgentsOfflineAsync(default);
            await Persistence.Concurrency.WaitForLockWaitersAsync(holder.Connection, 1);
            var accept = w.AcceptAsync(callId, agent);
            await Persistence.Concurrency.WaitForLockWaitersAsync(holder.Connection, 2);
            await holder.ReleaseAsync();

            var change = Assert.Single(await sweep, c => c.AgentId == agent);
            Assert.Equal([callId], change.ExpiredOfferCallIds);
            Assert.Equal(ErrorCodes.AgentNotAvailable, (await accept).Error?.Code);
            Assert.Equal("RINGING", await w.ScalarAsync<string>("select status from calls where id = @callId", new { callId }));
            w.Clock.Advance(TimeSpan.FromSeconds(6)); // the timeline catches up with the sweeper's instant (T+16 s)
            World.Ok(await w.AcceptAsync(callId, other)); // the call is still winnable by the agent that is alive
            await w.AssertSingleWinnerAsync(callId, other);
            await AssertCleanAsync(w, campaign);
        }
    }

    private async Task<(World W, string Campaign, string Agent, Guid CallId)> AssignedAndSilentAsync()
    {
        var w = fixture.NewWorld();
        var campaign = await w.CampaignAsync();
        var agent = (await w.AvailableAgentsAsync(campaign, 1))[0];
        var call = await w.RingAsync(campaign);
        World.Ok(await w.AcceptAsync(call.CallId, agent));
        w.Clock.Advance(World.Options.AssignedGrace + TimeSpan.FromSeconds(1)); // silent past the grace: the reaper wants it
        return (w, campaign, agent, call.CallId);
    }

    /// <summary>
    /// Agent last seen at T. The accept reads the world clock (T+10 s: seen 10 s ago, alive); the sweeper reads its own clock
    /// at T+16 s (past the 15 s TTL). Two clocks are two instants of one timeline: the accept read its time first but can
    /// reach the agent lock second. A single FakeClock cannot express that, because it never runs backwards.
    /// </summary>
    private async Task<(World W, string Campaign, string Agent, string Other, Guid CallId, PgAgentRepository Sweeper)> FreshForAcceptStaleForSweepAsync()
    {
        var w = fixture.NewWorld();
        var campaign = await w.CampaignAsync();
        var agents = await w.AvailableAgentsAsync(campaign, 2);
        var call = await w.RingAsync(campaign);
        w.Clock.Advance(TimeSpan.FromSeconds(10));
        World.Ok(await w.Agents.HeartbeatAsync(new(agents[1]), default)); // the other agent is alive for both clocks
        var sweeperClock = new FakeClock(w.Clock.UtcNow + TimeSpan.FromSeconds(6));
        return (w, campaign, agents[0], agents[1], call.CallId, new PgAgentRepository(w.Db, sweeperClock, World.Options));
    }

    private static async Task AssertEndedOnceAsync(World w, string campaign, Guid callId, string agent, string callStatus, string agentStatus)
    {
        Assert.Equal(callStatus, await w.ScalarAsync<string>("select status from calls where id = @callId", new { callId }));
        Assert.Equal(1L, await w.ScalarAsync<long>(
            "select count(*) from call_events where call_id = @callId and type in ('call.completed', 'call.failed')", new { callId }));
        Assert.Equal(agentStatus, await w.ScalarAsync<string>("select status from agents where id = @agent and current_call_id is null", new { agent }));
        await AssertCleanAsync(w, campaign);
    }

    private static async Task AssertCleanAsync(World w, string campaign)
    {
        await InvariantChecker.AssertNoneAsync(w, campaign);
        Assert.Equal(0, w.Db.TransactionRetries); // a deadlock would have been retried silently
    }

    /// <summary>A control connection (not counted as a waiter) holding the agent row until released.</summary>
    private sealed class AgentLock(NpgsqlConnection conn, NpgsqlTransaction tx) : IAsyncDisposable
    {
        public NpgsqlConnection Connection => conn;

        public static async Task<AgentLock> TakeAsync(PgFixture fixture, string agentId)
        {
            var conn = await fixture.OpenControlAsync();
            var tx = await conn.BeginTransactionAsync();
            await conn.ExecuteAsync("select id from agents where id = @agentId for update", new { agentId }, tx);
            return new AgentLock(conn, tx);
        }

        public Task ReleaseAsync() => tx.CommitAsync();

        public async ValueTask DisposeAsync()
        {
            await tx.DisposeAsync();
            await conn.DisposeAsync();
        }
    }
}
