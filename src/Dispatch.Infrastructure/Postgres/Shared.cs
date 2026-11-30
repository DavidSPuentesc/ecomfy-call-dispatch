using System.Text.Json;
using Dapper;
using Dispatch.Application;
using Dispatch.Domain;
using Npgsql;

namespace Dispatch.Infrastructure.Postgres;

/// <summary>SQL steps reused by several transactions. Every method runs inside the caller's transaction.</summary>
internal static class Shared
{
    /// <summary>Not a state change: a rejected claim on a call someone else won (lostClaims metric).</summary>
    public const string ClaimLost = "claim.lost";

    public static DateTimeOffset Utc(DateTime value) => new(DateTime.SpecifyKind(value, DateTimeKind.Utc));

    public static DateTimeOffset? Utc(DateTime? value) => value is null ? null : Utc(value.Value);

    public static string Json(object? data) => data is null ? "{}" : JsonSerializer.Serialize(data, JsonSerializerOptions.Web);

    public static Task AddEventAsync(NpgsqlConnection conn, NpgsqlTransaction tx,
        Guid callId, string? agentId, string type, DateTimeOffset at, object? payload = null) =>
        conn.ExecuteAsync(
            "insert into call_events (call_id, agent_id, type, payload, at) values (@callId, @agentId, @type, @payload::jsonb, @at)",
            new { callId, agentId, type, payload = Json(payload), at }, tx);

    /// <summary>
    /// Locks the matching PENDING offers in ascending id (bulk UPDATE gives no order, and crossed writers would deadlock),
    /// moves them to <paramref name="to"/> and logs one event per offer. Returns the affected (call, agent) pairs.
    /// </summary>
    public static async Task<IReadOnlyList<(Guid CallId, string AgentId)>> ClosePendingOffersAsync(
        NpgsqlConnection conn, NpgsqlTransaction tx, Guid? callId, string? agentId, OfferStatus to, string eventType, DateTimeOffset now)
    {
        const string filter = "(call_id = @callId or agent_id = @agentId) and status = 'PENDING'";
        await conn.ExecuteAsync($"select id from call_offers where {filter} order by id for update", new { callId, agentId }, tx);
        var rows = await conn.QueryAsync<(Guid, string)>(
            $"""
            with closed as (
              update call_offers set status = @to, responded_at = @now
               where {filter}
              returning call_id, agent_id)
            insert into call_events (call_id, agent_id, type, at)
            select call_id, agent_id, @eventType, @now from closed
            returning call_id, agent_id
            """,
            new { callId, agentId, to = to.ToString(), eventType, now }, tx);
        return rows.ToList();
    }

    // Dapper row (snake_case columns map to these properties)
    private sealed class CallHolder
    {
        public string Status { get; init; } = default!;
        public string? AssignedAgentId { get; init; } = default!;
    }

    /// <summary>
    /// Ends an ASSIGNED call (complete, hangup after assignment, reaper). Section 5 of docs/01-architecture.md:
    /// read the owner without lock, lock agent, CAS the call, free the agent only if it still holds THIS call.
    /// A call that is already terminal is an idempotent success with Changed = false.
    /// </summary>
    /// <param name="expectedAgentId">When set, only this agent may end the call (agent complete).</param>
    /// <param name="reaperSilentFor">Reaper only: after the agent lock, the agent must still be silent this long.</param>
    public static async Task<Result<CallEndedResult>> EndAssignedAsync(
        NpgsqlConnection conn, NpgsqlTransaction tx, IClock clock, Guid callId, string? expectedAgentId,
        CallStatus endStatus, string endReason, AgentStatus agentNext, string eventType, TimeSpan? reaperSilentFor)
    {
        var holder = await conn.QuerySingleOrDefaultAsync<CallHolder>(
            "select status, assigned_agent_id from calls where id = @callId", new { callId }, tx);
        if (holder is null) return Result<CallEndedResult>.Fail(ErrorCodes.NotFound, $"Call {callId} not found.");
        var status = Enum.Parse<CallStatus>(holder.Status);
        if (status != CallStatus.ASSIGNED) return Terminal(callId, status, holder.AssignedAgentId);
        var agentId = holder.AssignedAgentId!;
        if (expectedAgentId is not null && expectedAgentId != agentId)
            return Result<CallEndedResult>.Fail(ErrorCodes.InvalidTransition, $"Call {callId} is assigned to another agent.");

        var lastSeen = await conn.QuerySingleAsync<DateTime?>(
            "select last_seen_at from agents where id = @agentId for no key update", new { agentId }, tx);
        var now = clock.UtcNow; // after the agent lock
        if (reaperSilentFor is { } grace && lastSeen is not null && Utc(lastSeen.Value) > now - grace)
            return Result<CallEndedResult>.Ok(new(callId, status, false, agentId, [], null)); // heartbeat arrived meanwhile

        var ended = await conn.ExecuteAsync(
            """
            update calls set status = @endStatus, ended_at = @now, end_reason = @endReason
             where id = @callId and status = 'ASSIGNED' and assigned_agent_id = @agentId
            """,
            new { callId, agentId, now, endReason, endStatus = endStatus.ToString() }, tx);
        if (ended == 0)
        {
            // someone ended it between our unlocked read and the lock: report its final state
            var current = await conn.QuerySingleAsync<CallHolder>(
                "select status, assigned_agent_id from calls where id = @callId", new { callId }, tx);
            return Terminal(callId, Enum.Parse<CallStatus>(current.Status), current.AssignedAgentId);
        }

        await conn.ExecuteAsync(
            """
            update agents set status = @next, current_call_id = null
             where id = @agentId and status = 'BUSY' and current_call_id = @callId
            """,
            new { agentId, callId, next = agentNext.ToString() }, tx);
        await AddEventAsync(conn, tx, callId, agentId, eventType, now, new { endReason });
        return Result<CallEndedResult>.Ok(new(callId, endStatus, true, agentId, [], now));
    }

    private static Result<CallEndedResult> Terminal(Guid callId, CallStatus status, string? agentId) =>
        status is CallStatus.RECEIVED or CallStatus.RINGING
            ? Result<CallEndedResult>.Fail(ErrorCodes.InvalidTransition, $"Call {callId} is {status}, not ASSIGNED.")
            : Result<CallEndedResult>.Ok(new(callId, status, false, agentId, [], null));
}
