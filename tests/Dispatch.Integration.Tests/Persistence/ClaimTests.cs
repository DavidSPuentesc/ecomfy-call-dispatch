using Dispatch.Application;
using Dispatch.Domain;
using Dispatch.Infrastructure.Postgres;
using Npgsql;

namespace Dispatch.Integration.Tests.Persistence;

/// <summary>Scenario 1 and friends at the repository level: the database decides the single winner.</summary>
[Collection(PgCollection.Name)]
public sealed class ClaimTests(PgFixture fixture)
{
    [Fact]
    public async Task three_agents_accept_simultaneously_exactly_one_wins()
    {
        for (var i = 0; i < 200; i++)
        {
            var w = fixture.NewWorld();
            var campaign = await w.CampaignAsync();
            var agents = await w.AvailableAgentsAsync(campaign, 3 + i % 8); // 3..10 contenders
            var call = await w.RingAsync(campaign);
            Assert.Equal(agents.Length, call.OfferedAgentIds.Count);

            var results = await Concurrency.RaceAsync(agents.Select(a => (Func<Task<Result<AcceptOfferResult>>>)(() => w.AcceptAsync(call.CallId, a))).ToList());

            var winner = Assert.Single(results, r => r.IsSuccess).Value!;
            await w.AssertSingleWinnerAsync(call.CallId, winner.AgentId);
            Assert.Equal(agents.Except([winner.AgentId]).Order(), winner.LoserAgentIds.Order());
        }
    }

    [Fact]
    public async Task losers_receive_ALREADY_TAKEN()
    {
        for (var i = 0; i < 50; i++)
        {
            var w = fixture.NewWorld();
            var campaign = await w.CampaignAsync();
            var agents = await w.AvailableAgentsAsync(campaign, 3);
            var call = await w.RingAsync(campaign);

            var results = await Concurrency.RaceAsync(agents.Select(a => (Func<Task<Result<AcceptOfferResult>>>)(() => w.AcceptAsync(call.CallId, a))).ToList());

            Assert.All(results.Where(r => !r.IsSuccess), r => Assert.Equal(ErrorCodes.AlreadyTaken, r.Error!.Code));
            Assert.Equal(2, results.Count(r => !r.IsSuccess));
        }
    }

    [Fact]
    public async Task agent_cannot_win_two_calls_concurrently()
    {
        for (var i = 0; i < 50; i++)
        {
            var w = fixture.NewWorld();
            var campaign = await w.CampaignAsync();
            var agent = (await w.AvailableAgentsAsync(campaign, 1))[0];
            var x = await w.RingAsync(campaign);
            var y = await w.RingAsync(campaign);

            var results = await Concurrency.RaceAsync<Result<AcceptOfferResult>>([() => w.AcceptAsync(x.CallId, agent), () => w.AcceptAsync(y.CallId, agent)]);

            var won = Assert.Single(results, r => r.IsSuccess).Value!;
            Assert.Contains(results.Single(r => !r.IsSuccess).Error!.Code, new[] { ErrorCodes.AgentNotAvailable, ErrorCodes.OfferNotPending });
            Assert.Equal(1L, await w.ScalarAsync<long>("select count(*) from calls where assigned_agent_id = @agent and status = 'ASSIGNED'", new { agent }));
            Assert.Equal(won.CallId, await w.ScalarAsync<Guid>("select current_call_id from agents where id = @agent", new { agent }));
        }
    }

    [Fact]
    public async Task duplicate_webhook_sequential_creates_one_call()
    {
        var w = fixture.NewWorld();
        var campaign = await w.CampaignAsync();
        await w.AvailableAgentsAsync(campaign, 2);

        var first = await w.RingAsync(campaign, "SIM-DUP-SEQ-" + campaign);
        var again = await w.RingAsync(campaign, "SIM-DUP-SEQ-" + campaign);

        Assert.False(first.Duplicate);
        Assert.True(again.Duplicate);
        Assert.Equal(first.CallId, again.CallId);
        Assert.Empty(again.OfferedAgentIds);
        Assert.Equal(2L, await w.ScalarAsync<long>("select count(*) from call_offers where call_id = @id", new { id = first.CallId }));
    }

    [Fact]
    public async Task duplicate_webhook_concurrent_x10_creates_one_call()
    {
        var w = fixture.NewWorld();
        var campaign = await w.CampaignAsync();
        await w.AvailableAgentsAsync(campaign, 3);
        var providerCallId = "SIM-DUP-X10-" + campaign;

        var results = await Concurrency.RaceAsync(Enumerable.Range(0, 10)
            .Select(_ => (Func<Task<ReceiveCallResult>>)(() => w.RingAsync(campaign, providerCallId))).ToList());

        Assert.Single(results, r => !r.Duplicate);
        Assert.Single(results.Select(r => r.CallId).Distinct());
        Assert.Equal(1L, await w.ScalarAsync<long>("select count(*) from calls where provider_call_id = @providerCallId", new { providerCallId }));
        Assert.Equal(3L, await w.ScalarAsync<long>("select count(*) from call_offers where call_id = @id", new { id = results[0].CallId }));
    }

    [Fact]
    public async Task late_accept_after_expiry_is_rejected()
    {
        var w = fixture.NewWorld();
        var campaign = await w.CampaignAsync();
        var agents = await w.AvailableAgentsAsync(campaign, 2);
        var call = await w.RingAsync(campaign);

        w.Clock.Advance(World.Options.RingTimeout); // exactly at ring_expires_at the expiry wins
        foreach (var a in agents) World.Ok(await w.Agents.HeartbeatAsync(new(a), default)); // agents are alive; only the ring expired
        Assert.Equal(ErrorCodes.CallExpired, (await w.AcceptAsync(call.CallId, agents[0])).Error?.Code);

        var expired = Assert.Single(await w.Calls.ExpireRingingAsync(default), e => e.CallId == call.CallId);
        Assert.Equal(agents.Order(), expired.ExpiredOfferAgentIds.Order());
        Assert.Equal(ErrorCodes.CallExpired, (await w.AcceptAsync(call.CallId, agents[1])).Error?.Code);
        Assert.Equal("UNANSWERED", await w.ScalarAsync<string>("select status from calls where id = @id", new { id = call.CallId }));
        Assert.Equal(0L, await w.ScalarAsync<long>("select count(*) from call_offers where call_id = @id and status <> 'EXPIRED'", new { id = call.CallId }));
    }

    [Fact]
    public async Task losers_are_logged_as_lost_claims()
    {
        var w = fixture.NewWorld();
        var campaign = await w.CampaignAsync();
        var agents = await w.AvailableAgentsAsync(campaign, 2);
        var call = await w.RingAsync(campaign);

        World.Ok(await w.AcceptAsync(call.CallId, agents[0]));
        Assert.Equal(ErrorCodes.AlreadyTaken, (await w.AcceptAsync(call.CallId, agents[1])).Error?.Code);

        var events = await w.Calls.GetEventsAsync(call.CallId, default);
        Assert.Equal(
            [EventTypes.CallReceived, EventTypes.CallPersisted, EventTypes.OffersCreated,
             EventTypes.AcceptReceived, EventTypes.OfferCancelled, EventTypes.CallAssigned, "claim.lost"],
            events.Select(e => e.Type));
    }

    [Fact]
    public async Task stale_complete_does_not_free_agent_on_new_call()
    {
        var w = fixture.NewWorld();
        var campaign = await w.CampaignAsync();
        var agent = (await w.AvailableAgentsAsync(campaign, 1))[0];

        var c1 = await w.RingAsync(campaign);
        World.Ok(await w.AcceptAsync(c1.CallId, agent));
        Assert.True(World.Ok(await w.Calls.CompleteAsync(new(c1.CallId, agent), default)).Changed);

        var c2 = await w.RingAsync(campaign);
        World.Ok(await w.AcceptAsync(c2.CallId, agent));
        var repeat = World.Ok(await w.Calls.CompleteAsync(new(c1.CallId, agent), default));

        Assert.False(repeat.Changed);
        Assert.Equal(c2.CallId, await w.ScalarAsync<Guid>("select current_call_id from agents where id = @agent and status = 'BUSY'", new { agent }));
    }

    [Fact]
    public async Task retry_wrapper_retries_deadlocks_then_returns_RETRY_EXHAUSTED()
    {
        var w = fixture.NewWorld();
        var attempts = 0;

        var once = await w.Db.InTransactionAsync<int>((_, _) => ++attempts == 1 ? throw Deadlock() : Task.FromResult(Result<int>.Ok(attempts)), default);
        Assert.Equal(2, once.Value);
        Assert.Equal(1, w.Db.TransactionRetries);

        attempts = 0;
        var always = await w.Db.InTransactionAsync<int>((_, _) => { attempts++; throw Deadlock(); }, default);
        Assert.Equal(ErrorCodes.RetryExhausted, always.Error?.Code);
        Assert.Equal(PostgresDb.MaxAttempts, attempts);
        Assert.Equal(1 + PostgresDb.MaxAttempts, w.Db.TransactionRetries);
    }

    private static PostgresException Deadlock() => new("deadlock detected", "ERROR", "ERROR", PostgresErrorCodes.DeadlockDetected);
}
