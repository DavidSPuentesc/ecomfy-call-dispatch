using Dapper;
using Dispatch.Integration.Tests.Persistence;

namespace Dispatch.Integration.Tests.Scenarios;

/// <summary>
/// The SQL invariants of docs/03-test-plan.md ("Verificación final por SQL"), checked after every scenario.
/// Scoped to one campaign: every test seeds its own, so a test never trips on rows left by another one.
/// Each query returns one readable line per violation.
/// </summary>
public static class InvariantChecker
{
    private static readonly string[] Checks =
    [
        // a call has at most one winner
        """
        select 'call ' || o.call_id || ' has ' || count(*) || ' ACCEPTED offers'
          from call_offers o join calls c on c.id = o.call_id
         where c.campaign_id = @campaignId and o.status = 'ACCEPTED'
         group by o.call_id having count(*) > 1
        """,
        // an agent has at most one ASSIGNED call
        """
        select 'agent ' || assigned_agent_id || ' has ' || count(*) || ' ASSIGNED calls'
          from calls where campaign_id = @campaignId and status = 'ASSIGNED'
         group by assigned_agent_id having count(*) > 1
        """,
        // a call that got a winner has exactly one ACCEPTED offer; a call without a winner has none
        """
        select 'call ' || c.id || ' (' || c.status || ', winner ' || coalesce(c.assigned_agent_id, 'none') || ') has ' || n.accepted || ' ACCEPTED offers'
          from calls c
          cross join lateral (select count(*) as accepted from call_offers o where o.call_id = c.id and o.status = 'ACCEPTED') n
         where c.campaign_id = @campaignId and n.accepted <> (case when c.assigned_agent_id is null then 0 else 1 end)
        """,
        // ...and that offer is the winner's
        """
        select 'call ' || c.id || ' was won by ' || coalesce(c.assigned_agent_id, 'nobody') || ' but the ACCEPTED offer is ' || o.agent_id || '''s'
          from calls c join call_offers o on o.call_id = c.id and o.status = 'ACCEPTED'
         where c.campaign_id = @campaignId and o.agent_id is distinct from c.assigned_agent_id
        """,
        // an ASSIGNED call is held by its agent (BUSY, current_call_id = the call)
        """
        select 'call ' || c.id || ' is ASSIGNED to ' || c.assigned_agent_id || ' but the agent is ' || coalesce(a.status, 'missing') || ' on ' || coalesce(a.current_call_id::text, 'no call')
          from calls c left join agents a on a.id = c.assigned_agent_id
         where c.campaign_id = @campaignId and c.status = 'ASSIGNED'
           and (a.current_call_id is distinct from c.id or a.status <> 'BUSY')
        """,
        // and the other way round: an agent only holds its own ASSIGNED call (no terminal call stays held)
        """
        select 'agent ' || a.id || ' holds call ' || a.current_call_id || ' which is ' || coalesce(c.status, 'missing') || ' for ' || coalesce(c.assigned_agent_id, 'nobody')
          from agents a left join calls c on c.id = a.current_call_id
         where a.id in (select agent_id from agent_campaigns where campaign_id = @campaignId)
           and a.current_call_id is not null
           and (c.status is distinct from 'ASSIGNED' or c.assigned_agent_id is distinct from a.id)
        """,
        // no PENDING offer outlives the ringing phase
        """
        select 'offer ' || o.id || ' is PENDING on ' || c.status || ' call ' || c.id
          from call_offers o join calls c on c.id = o.call_id
         where c.campaign_id = @campaignId and o.status = 'PENDING' and c.status <> 'RINGING'
        """,
        // BUSY <=> holds a call (catches a leaked BUSY agent with no call)
        """
        select 'agent ' || id || ' is ' || status || ' with current_call_id ' || coalesce(current_call_id::text, 'null')
          from agents
         where id in (select agent_id from agent_campaigns where campaign_id = @campaignId)
           and (status = 'BUSY') <> (current_call_id is not null)
        """,
        // only an AVAILABLE agent can have a PENDING offer
        """
        select 'agent ' || a.id || ' is ' || a.status || ' but has PENDING offer ' || o.id
          from call_offers o join calls c on c.id = o.call_id join agents a on a.id = o.agent_id
         where c.campaign_id = @campaignId and o.status = 'PENDING' and a.status <> 'AVAILABLE'
        """,
        // No "event timestamps never go back" check: an accept reads @now after its agent lock, can then wait on an offer
        // lock held by another transaction and insert an older timestamp with a higher id. Order is asserted per scenario.
    ];

    public static async Task<IReadOnlyList<string>> ViolationsAsync(World world, string campaignId)
    {
        await using var conn = await world.Fixture.DataSource.OpenConnectionAsync();
        var violations = new List<string>();
        foreach (var sql in Checks) violations.AddRange(await conn.QueryAsync<string>(sql, new { campaignId }));
        return violations;
    }

    public static async Task AssertNoneAsync(World world, string campaignId)
    {
        var violations = await ViolationsAsync(world, campaignId);
        Assert.True(violations.Count == 0, "invariant violations:\n" + string.Join("\n", violations));
    }
}
