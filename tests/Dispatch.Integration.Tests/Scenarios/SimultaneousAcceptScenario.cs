using System.Net;
using Dispatch.Application;
using Dispatch.Integration.Tests.Persistence;

namespace Dispatch.Integration.Tests.Scenarios;

/// <summary>Scenario 1: N agents press "accept" at the same instant over HTTP; the database picks exactly one.</summary>
[Collection(PgCollection.Name)]
public sealed class SimultaneousAcceptScenario(PgFixture fixture)
{
    // Same name as the repository-level test on purpose: scripts/verify.sh --race runs both.
    [Fact]
    public async Task three_agents_accept_simultaneously_exactly_one_wins()
    {
        using var host = new ScenarioHost(fixture);
        for (var i = 0; i < 200; i++)
        {
            var campaign = await host.World.CampaignAsync();
            var agents = await host.World.AvailableAgentsAsync(campaign, 3 + i % 8); // 3..10 contenders
            var callId = await host.RingAsync(campaign);

            // Barrier: no request leaves before all of them are ready; each one gets its own connection and transaction.
            var results = await Persistence.Concurrency.RaceAsync(agents
                .Select(a => (Func<Task<(HttpStatusCode Status, string? Code)>>)(() => host.CallActionAsync(callId, "accept", a)))
                .ToList());

            var winner = agents[Array.IndexOf(results, Assert.Single(results, r => r.Status == HttpStatusCode.OK))];
            Assert.All(results.Where(r => r.Status != HttpStatusCode.OK), r => Assert.Equal((HttpStatusCode.Conflict, ErrorCodes.AlreadyTaken), r));
            await host.World.AssertSingleWinnerAsync(callId, winner);
            await host.AssertInvariantsAsync(campaign);
        }
        // contention on one call row is a wait, never a deadlock
        Assert.Equal(0, (await host.MetricsAsync()).GetProperty("transactionRetries").GetInt64());
    }
}
