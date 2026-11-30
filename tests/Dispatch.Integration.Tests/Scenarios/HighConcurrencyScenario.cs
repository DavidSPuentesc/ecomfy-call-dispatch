using Dapper;
using Dispatch.Application;
using Dispatch.Integration.Tests.Persistence;
using Microsoft.Extensions.DependencyInjection;

namespace Dispatch.Integration.Tests.Scenarios;

/// <summary>
/// Scenario 2 as a test: 500 calls through the real use cases with a seeded bot set, asserting correctness only.
/// The performance numbers come from tools/Dispatch.Simulator (load), not from here.
/// </summary>
[Collection(PgCollection.Name)]
public sealed class HighConcurrencyScenario(PgFixture fixture)
{
    private const int Seed = 42, Calls = 500, Agents = 50, CallsPerWave = 10;

    // Every outcome a bot may legitimately get when it loses a race. Anything else (RETRY_EXHAUSTED, AGENT_NOT_AVAILABLE...) is a bug.
    private static readonly string[] ExpectedLosses = [ErrorCodes.AlreadyTaken, ErrorCodes.CallExpired, ErrorCodes.OfferNotPending];

    [Fact]
    public async Task five_hundred_calls_with_seeded_bots_leave_zero_violations()
    {
        using var host = new ScenarioHost(fixture);
        var rng = new Random(Seed);
        var campaign = await host.World.CampaignAsync();
        var agents = await host.World.AvailableAgentsAsync(campaign, Agents);

        using var scope = host.Factory.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var receive = sp.GetRequiredService<IUseCase<ReceiveCallCommand, ReceiveCallResult>>();
        var accept = sp.GetRequiredService<IUseCase<AcceptOfferCommand, AcceptOfferResult>>();
        var reject = sp.GetRequiredService<IUseCase<RejectOfferCommand, RejectOfferResult>>();
        var hangup = sp.GetRequiredService<IUseCase<HangupCommand, CallEndedResult>>();
        var complete = sp.GetRequiredService<IUseCase<CompleteCallCommand, CallEndedResult>>();
        var heartbeat = sp.GetRequiredService<IUseCase<HeartbeatCommand, Unit>>();

        for (var wave = 0; wave < Calls / CallsPerWave; wave++)
        {
            // 1) CallsPerWave calls arrive at once; every agent is free, so each call rings all of them
            var providerIds = Enumerable.Range(0, CallsPerWave).Select(i => $"SIM-{campaign}-{wave}-{i}").ToArray();
            var rung = (await AllAtOnceAsync(providerIds.Select(p =>
                (Func<Task<Result<ReceiveCallResult>>>)(() => receive.ExecuteAsync(World.Incoming(campaign, p), default))))).Select(World.Ok).ToArray();
            Assert.All(rung, r => Assert.Equal(Agents, r.OfferedAgentIds.Count));

            // 2) bots decide from the seed, in a fixed order, before anything runs: same seed, same decisions
            var bots = new List<Func<Task<string?>>>();
            foreach (var agent in agents)
            {
                var callId = rung[rng.Next(rung.Length)].CallId;
                var roll = rng.Next(100);
                if (roll < 70) bots.Add(async () => ErrorOf(await accept.ExecuteAsync(new(callId, agent), default)));
                else if (roll < 85) bots.Add(async () => ErrorOf(await reject.ExecuteAsync(new(callId, agent), default)));
                // else: the agent ignores the ring
            }
            for (var i = 0; i < rung.Length; i++)
            {
                var providerCallId = providerIds[i];
                if (rng.Next(100) < 10) bots.Add(async () => ErrorOf(await hangup.ExecuteAsync(new("simulated", providerCallId, null), default)));
            }

            // 3) accepts, rejects and caller hangups all race each other
            var outcomes = await AllAtOnceAsync(bots);
            Assert.All(outcomes.Where(code => code is not null), code => Assert.Contains(code, ExpectedLosses));

            // 4) winners finish their calls, then the ring times out for whatever is still ringing
            List<(Guid CallId, string AgentId)> assigned;
            await using (var conn = await fixture.DataSource.OpenConnectionAsync())
                assigned = (await conn.QueryAsync<(Guid, string)>(
                    "select id, assigned_agent_id from calls where campaign_id = @campaign and status = 'ASSIGNED'", new { campaign })).ToList();
            var completed = await AllAtOnceAsync(assigned.Select(a =>
                (Func<Task<Result<CallEndedResult>>>)(() => complete.ExecuteAsync(new(a.CallId, a.AgentId), default))));
            Assert.All(completed, c => Assert.True(World.Ok(c).Changed));

            host.World.Clock.Advance(World.Options.RingTimeout);
            await AllAtOnceAsync(agents.Select(a => (Func<Task<Result<Unit>>>)(() => heartbeat.ExecuteAsync(new(a), default)))); // still online
            await host.TickAsync();
        }

        Assert.Equal((long)Calls, await host.World.ScalarAsync<long>("select count(*) from calls where campaign_id = @campaign", new { campaign }));
        Assert.Equal(0L, await host.World.ScalarAsync<long>(
            "select count(*) from calls where campaign_id = @campaign and status in ('RECEIVED', 'RINGING', 'ASSIGNED')", new { campaign }));
        // every won call was completed: by its agent, or by a caller hangup that landed after the accept
        var wins = await host.World.ScalarAsync<long>(
            "select count(*) from calls where campaign_id = @campaign and assigned_agent_id is not null", new { campaign });
        Assert.Equal(wins, await host.World.ScalarAsync<long>(
            "select count(*) from calls where campaign_id = @campaign and status = 'COMPLETED'", new { campaign }));
        Assert.True(wins > Calls / 2, $"only {wins} of {Calls} calls were won; the bots are not exercising the claim");
        await host.AssertInvariantsAsync(campaign);
        Assert.Equal(0, (await host.MetricsAsync()).GetProperty("transactionRetries").GetInt64());
    }

    private static string? ErrorOf<T>(Result<T> result) => result.IsSuccess ? null : result.Error!.Code;

    /// <summary>
    /// Releases every operation at once from one gate. Async gate instead of a Barrier: 50 contenders blocking pool threads
    /// would starve the thread pool; awaiting a TaskCompletionSource does not.
    /// </summary>
    private static Task<T[]> AllAtOnceAsync<T>(IEnumerable<Func<Task<T>>> operations)
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var tasks = operations.Select(async op => { await gate.Task; return await op(); }).ToList();
        gate.SetResult();
        return Task.WhenAll(tasks);
    }
}
