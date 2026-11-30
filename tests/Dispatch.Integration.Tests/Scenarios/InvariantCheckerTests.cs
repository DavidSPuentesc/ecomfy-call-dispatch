using Dapper;
using Dispatch.Integration.Tests.Persistence;

namespace Dispatch.Integration.Tests.Scenarios;

/// <summary>The checker must catch what it claims to catch: break a clean race result by hand and read the report.</summary>
[Collection(PgCollection.Name)]
public sealed class InvariantCheckerTests(PgFixture fixture)
{
    [Fact]
    public async Task invariant_checker_reports_corrupted_state()
    {
        var w = fixture.NewWorld();
        var campaign = await w.CampaignAsync();
        var agents = await w.AvailableAgentsAsync(campaign, 2);
        var call = await w.RingAsync(campaign);
        World.Ok(await w.AcceptAsync(call.CallId, agents[0]));
        Assert.Empty(await InvariantChecker.ViolationsAsync(w, campaign));

        // what a buggy transaction could leave behind (only this test's campaign is touched)
        await using (var conn = await fixture.DataSource.OpenConnectionAsync())
        {
            var args = new { callId = call.CallId, winner = agents[0], loser = agents[1] };
            await conn.ExecuteAsync("update agents set status = 'AVAILABLE', current_call_id = null where id = @winner", args);
            await conn.ExecuteAsync("update call_offers set status = 'PENDING' where call_id = @callId and agent_id = @loser", args);
            await conn.ExecuteAsync("update agents set status = 'BUSY' where id = @loser", args);
        }

        var violations = await InvariantChecker.ViolationsAsync(w, campaign);
        Assert.Contains(violations, v => v.Contains("is ASSIGNED to") && v.Contains("AVAILABLE"));
        Assert.Contains(violations, v => v.Contains("is PENDING on ASSIGNED call"));
        Assert.Contains(violations, v => v.Contains("is BUSY with current_call_id null"));
        Assert.Contains(violations, v => v.Contains("is BUSY but has PENDING offer"));
    }
}
