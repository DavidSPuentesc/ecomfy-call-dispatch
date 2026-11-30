using System.Text.Json;
using Dapper;
using Dispatch.Application;
using Dispatch.Domain;
using Npgsql;
using static Dispatch.Infrastructure.Postgres.Shared;

namespace Dispatch.Infrastructure.Postgres;

/// <summary>
/// Calls and offers. Every mutating method is one transaction; lock order is always agent -> call -> offers by id.
/// Agents are locked FOR NO KEY UPDATE (not FOR UPDATE) so that FK checks from call_events/call_offers inserts,
/// which take KEY SHARE on the agent row, never wait on (and deadlock with) a claim.
/// </summary>
public sealed class PgCallRepository(PostgresDb db, IClock clock, DispatchOptions options) : ICallRepository
{
    // Dapper row (snake_case columns map to these properties)
    private sealed class CallState
    {
        public string Status { get; init; } = default!;
        public DateTime? RingExpiresAt { get; init; } = default!;
    }

    public Task<Result<ReceiveCallResult>> ReceiveCallAsync(ReceiveCallCommand c, DateTimeOffset receivedAt, CancellationToken ct) =>
        db.InTransactionAsync(async (conn, tx) =>
        {
            if (!await conn.ExecuteScalarAsync<bool>("select exists(select 1 from campaigns where id = @id)", new { id = c.CampaignId }, tx))
                return Result<ReceiveCallResult>.Fail(ErrorCodes.NotFound, $"Campaign {c.CampaignId} not found.");

            // idempotency lives in UNIQUE(provider, provider_call_id): a concurrent duplicate waits here, then gets no row
            var callId = await conn.ExecuteScalarAsync<Guid?>(
                """
                insert into calls (id, provider, provider_call_id, from_number, campaign_id, product, status, provider_connect_ms, received_at)
                values (@id, @Provider, @ProviderCallId, @From, @CampaignId, @Product, 'RECEIVED', @ProviderConnectMs, @receivedAt)
                on conflict (provider, provider_call_id) do nothing
                returning id
                """,
                new { id = Guid.CreateVersion7(), c.Provider, c.ProviderCallId, c.From, c.CampaignId, c.Product, c.ProviderConnectMs, receivedAt }, tx);
            if (callId is null)
            {
                var existing = await conn.QuerySingleAsync<(Guid Id, string Status, DateTime? RingExpiresAt)>(
                    "select id, status, ring_expires_at from calls where provider = @Provider and provider_call_id = @ProviderCallId", c, tx);
                return Result<ReceiveCallResult>.Ok(new(existing.Id, Enum.Parse<CallStatus>(existing.Status), true, Utc(existing.RingExpiresAt), []));
            }

            var id = callId.Value;
            await AddEventAsync(conn, tx, id, null, EventTypes.CallReceived, receivedAt, new { c.OccurredAt });
            await AddEventAsync(conn, tx, id, null, EventTypes.CallPersisted, clock.UtcNow);

            // FOR SHARE: many incoming calls may read the same agents at once, but an accept or an OFFLINE
            // transition on one of them waits until these offers exist (and the WHERE is re-checked if it was first).
            var cutoff = clock.UtcNow - options.HeartbeatTtl;
            var candidates = (await conn.QueryAsync<string>(
                """
                select a.id from agents a
                 where a.status = 'AVAILABLE' and a.current_call_id is null and a.last_seen_at > @cutoff
                   and exists (select 1 from agent_campaigns ac where ac.agent_id = a.id and ac.campaign_id = @CampaignId)
                   and exists (select 1 from agent_products ap where ap.agent_id = a.id and ap.product = @Product)
                 order by a.id
                   for share of a
                """,
                new { cutoff, c.CampaignId, c.Product }, tx)).ToArray();

            var now = clock.UtcNow; // after the agent locks
            if (candidates.Length == 0)
            {
                await conn.ExecuteAsync(
                    "update calls set status = 'NO_AGENT_AVAILABLE', ended_at = @now, end_reason = 'no_agent' where id = @id and status = 'RECEIVED'",
                    new { id, now }, tx);
                await AddEventAsync(conn, tx, id, null, EventTypes.CallNoAgent, now);
                return Result<ReceiveCallResult>.Ok(new(id, CallStatus.NO_AGENT_AVAILABLE, false, null, []));
            }

            var expiresAt = now + options.RingTimeout;
            await conn.ExecuteAsync(
                "update calls set status = 'RINGING', ringing_at = @now, ring_expires_at = @expiresAt where id = @id and status = 'RECEIVED'",
                new { id, now, expiresAt }, tx);
            await conn.ExecuteAsync(
                "insert into call_offers (call_id, agent_id, status, offered_at) select @id, unnest(@candidates), 'PENDING', @now",
                new { id, candidates, now }, tx);
            await AddEventAsync(conn, tx, id, null, EventTypes.OffersCreated, now, new { offers = candidates.Length, ringExpiresAt = expiresAt });
            return Result<ReceiveCallResult>.Ok(new(id, CallStatus.RINGING, false, expiresAt, candidates));
        }, ct);

    public async Task<Result<AcceptOfferResult>> AcceptOfferAsync(AcceptOfferCommand c, DateTimeOffset requestedAt, CancellationToken ct)
    {
        var result = await db.InTransactionAsync(async (conn, tx) =>
        {
            // 1) lock the agent and check it can take calls
            var cutoff = clock.UtcNow - options.HeartbeatTtl;
            var agent = await conn.ExecuteScalarAsync<string?>(
                """
                select id from agents
                 where id = @AgentId and status = 'AVAILABLE' and current_call_id is null and last_seen_at > @cutoff
                   for no key update
                """,
                new { c.AgentId, cutoff }, tx);
            if (agent is null)
            {
                var exists = await conn.ExecuteScalarAsync<bool>("select exists(select 1 from agents where id = @AgentId)", c, tx);
                return exists
                    ? Result<AcceptOfferResult>.Fail(ErrorCodes.AgentNotAvailable, $"Agent {c.AgentId} is not AVAILABLE.")
                    : Result<AcceptOfferResult>.Fail(ErrorCodes.NotFound, $"Agent {c.AgentId} not found.");
            }

            // @now is read AFTER the agent lock: if this accept waited, expiry is judged at decision time
            var now = clock.UtcNow;

            // 2) claim the call: compare-and-swap, the invariant "one winner per call"
            var claimed = await conn.ExecuteAsync(
                """
                update calls set status = 'ASSIGNED', assigned_agent_id = @AgentId, assigned_at = @now
                 where id = @CallId and status = 'RINGING' and assigned_agent_id is null and ring_expires_at > @now
                """,
                new { c.CallId, c.AgentId, now }, tx);
            if (claimed == 0)
            {
                var call = await conn.QuerySingleOrDefaultAsync<CallState>(
                    "select status, ring_expires_at from calls where id = @CallId", c, tx);
                if (call is null) return Result<AcceptOfferResult>.Fail(ErrorCodes.NotFound, $"Call {c.CallId} not found.");
                return Enum.Parse<CallStatus>(call.Status) is CallStatus.ASSIGNED or CallStatus.COMPLETED or CallStatus.FAILED
                    ? Result<AcceptOfferResult>.Fail(ErrorCodes.AlreadyTaken, "Another agent took this call.")
                    : Result<AcceptOfferResult>.Fail(ErrorCodes.CallExpired, $"Call is {call.Status}; it is no longer ringing.");
            }

            // 3) + 5) lock every offer this transaction touches in id order, then cancel the others.
            //    4) is checked first so a missing offer rolls everything back.
            await conn.ExecuteAsync(
                "select id from call_offers where (call_id = @CallId or agent_id = @AgentId) and status = 'PENDING' order by id for update",
                c, tx);
            var accepted = await conn.ExecuteAsync(
                """
                update call_offers set status = 'ACCEPTED', responded_at = @now
                 where call_id = @CallId and agent_id = @AgentId and status = 'PENDING'
                """,
                new { c.CallId, c.AgentId, now }, tx);
            if (accepted == 0)
                return Result<AcceptOfferResult>.Fail(ErrorCodes.OfferNotPending, $"Agent {c.AgentId} has no pending offer for this call.");

            await AddEventAsync(conn, tx, c.CallId, c.AgentId, EventTypes.AcceptReceived, requestedAt);
            var cancelled = await ClosePendingOffersAsync(conn, tx, c.CallId, c.AgentId, OfferStatus.CANCELLED, EventTypes.OfferCancelled, now);

            // 6) occupy the agent last, so a loser can never hit ux_agents_current_call (23505) instead of a 409
            var occupied = await conn.ExecuteAsync(
                "update agents set status = 'BUSY', current_call_id = @CallId where id = @AgentId and status = 'AVAILABLE' and current_call_id is null",
                c, tx);
            if (occupied != 1) throw new InvalidOperationException($"Agent {c.AgentId} changed under its own lock."); // impossible: locked in step 1

            // 7) events (accept.received was logged before the cancellations so the log reads in causal order)
            await AddEventAsync(conn, tx, c.CallId, c.AgentId, EventTypes.CallAssigned, now);

            return Result<AcceptOfferResult>.Ok(new(
                c.CallId, c.AgentId, CallStatus.ASSIGNED, now,
                cancelled.Where(o => o.CallId == c.CallId).Select(o => o.AgentId).ToList(),
                cancelled.Where(o => o.CallId != c.CallId).Select(o => o.CallId).Distinct().ToList()));
        }, ct);

        if (result.Error?.Code == ErrorCodes.AlreadyTaken)
            await AppendEventsAsync([new DomainEvent(ClaimLost, c.CallId, c.AgentId, clock.UtcNow, new { requestedAt })], ct);
        return result;
    }

    public Task<Result<RejectOfferResult>> RejectOfferAsync(RejectOfferCommand c, CancellationToken ct) =>
        db.InTransactionAsync(async (conn, tx) =>
        {
            var now = clock.UtcNow;
            var rejected = await conn.ExecuteAsync(
                "update call_offers set status = 'REJECTED', responded_at = @now where call_id = @CallId and agent_id = @AgentId and status = 'PENDING'",
                new { c.CallId, c.AgentId, now }, tx);
            if (rejected == 0) return await OfferMissing<RejectOfferResult>(conn, tx, c.CallId, c.AgentId);
            await AddEventAsync(conn, tx, c.CallId, c.AgentId, EventTypes.OfferRejected, now);
            return Result<RejectOfferResult>.Ok(new(c.CallId, c.AgentId, now));
        }, ct);

    public Task<Result<Unit>> AckOfferAsync(AckOfferCommand c, CancellationToken ct) =>
        db.InTransactionAsync(async (conn, tx) =>
        {
            var exists = await conn.ExecuteScalarAsync<bool>(
                "select exists(select 1 from call_offers where call_id = @CallId and agent_id = @AgentId)", c, tx);
            if (!exists) return await OfferMissing<Unit>(conn, tx, c.CallId, c.AgentId);
            await AddEventAsync(conn, tx, c.CallId, c.AgentId, EventTypes.OfferDelivered, clock.UtcNow);
            return Result<Unit>.Ok(default);
        }, ct);

    private static async Task<Result<T>> OfferMissing<T>(NpgsqlConnection conn, NpgsqlTransaction tx, Guid callId, string agentId)
    {
        var callExists = await conn.ExecuteScalarAsync<bool>("select exists(select 1 from calls where id = @callId)", new { callId }, tx);
        return callExists
            ? Result<T>.Fail(ErrorCodes.OfferNotPending, $"Agent {agentId} has no pending offer for this call.")
            : Result<T>.Fail(ErrorCodes.NotFound, $"Call {callId} not found.");
    }

    public async Task<Result<CallEndedResult>> HangupAsync(HangupCommand c, CancellationToken ct)
    {
        Guid? assignedCallId = null;
        var ringing = await db.InTransactionAsync(async (conn, tx) =>
        {
            var callId = await FindByProviderAsync(conn, tx, c.Provider, c.ProviderCallId);
            if (callId is null) return Result<CallEndedResult>.Fail(ErrorCodes.NotFound, $"Unknown provider call {c.ProviderCallId}.");

            // CAS on the call row: hangup vs accept is decided by whoever locks the call first
            var now = clock.UtcNow;
            var status = await conn.ExecuteScalarAsync<string?>(
                """
                update calls set status = 'ABANDONED', ended_at = @now, end_reason = 'caller_hangup'
                 where id = @callId and status = 'RINGING'
                returning status
                """,
                new { callId, now }, tx);
            if (status is null)
            {
                var current = Enum.Parse<CallStatus>(await conn.ExecuteScalarAsync<string>("select status from calls where id = @callId", new { callId }, tx) ?? "");
                if (current == CallStatus.ASSIGNED) assignedCallId = callId; // handled below in a NEW transaction
                return Result<CallEndedResult>.Ok(new(callId.Value, current, false, null, [], null));
            }
            var cancelled = await ClosePendingOffersAsync(conn, tx, callId, null, OfferStatus.CANCELLED, EventTypes.OfferCancelled, now);
            await AddEventAsync(conn, tx, callId.Value, null, EventTypes.CallAbandoned, now);
            return Result<CallEndedResult>.Ok(new(callId.Value, CallStatus.ABANDONED, true, null, cancelled.Select(o => o.AgentId).ToList(), now));
        }, ct);

        // never ask for the agent lock while holding the call lock: the assigned branch starts over in its own transaction
        if (assignedCallId is { } id)
            return await db.InTransactionAsync((conn, tx) => EndAssignedAsync(conn, tx, clock, id, null,
                CallStatus.COMPLETED, "caller_hangup", AgentStatus.AVAILABLE, EventTypes.CallCompleted, null, options.HeartbeatTtl), ct);
        return ringing;
    }

    public Task<Result<CallEndedResult>> CompleteAsync(CompleteCallCommand c, CancellationToken ct) =>
        db.InTransactionAsync((conn, tx) => EndAssignedAsync(conn, tx, clock, c.CallId, c.AgentId,
            CallStatus.COMPLETED, "agent_complete", AgentStatus.AVAILABLE, EventTypes.CallCompleted, null, options.HeartbeatTtl), ct);

    public Task<Result<CallEndedResult>> CompleteByProviderAsync(ProviderCompletedCommand c, CancellationToken ct) =>
        db.InTransactionAsync(async (conn, tx) =>
        {
            var callId = await FindByProviderAsync(conn, tx, c.Provider, c.ProviderCallId);
            if (callId is null) return Result<CallEndedResult>.Fail(ErrorCodes.NotFound, $"Unknown provider call {c.ProviderCallId}.");
            return await EndAssignedAsync(conn, tx, clock, callId.Value, null,
                CallStatus.COMPLETED, "provider_completed", AgentStatus.AVAILABLE, EventTypes.CallCompleted, null, options.HeartbeatTtl);
        }, ct);

    private static Task<Guid?> FindByProviderAsync(NpgsqlConnection conn, NpgsqlTransaction tx, string provider, string providerCallId) =>
        conn.ExecuteScalarAsync<Guid?>("select id from calls where provider = @provider and provider_call_id = @providerCallId",
            new { provider, providerCallId }, tx);

    public async Task<IReadOnlyList<ExpiredCall>> ExpireRingingAsync(CancellationToken ct)
    {
        var result = await db.InTransactionAsync<IReadOnlyList<ExpiredCall>>(async (conn, tx) =>
        {
            // exactly at ring_expires_at the expiry wins ('<=' here, '>' in the accept).
            // NO KEY UPDATE, not UPDATE: event/offer inserts take KEY SHARE on the call (FK) and must not wait on us.
            var now = clock.UtcNow;
            var ids = (await conn.QueryAsync<Guid>(
                """
                update calls set status = 'UNANSWERED', ended_at = @now, end_reason = 'ring_timeout'
                 where id in (select id from calls where status = 'RINGING' and ring_expires_at <= @now order by id for no key update)
                   and status = 'RINGING'
                returning id
                """,
                new { now }, tx)).ToArray();
            if (ids.Length == 0) return Result<IReadOnlyList<ExpiredCall>>.Ok([]);

            await conn.ExecuteAsync("select id from call_offers where call_id = any(@ids) and status = 'PENDING' order by id for update", new { ids }, tx);
            var expired = (await conn.QueryAsync<(Guid CallId, string AgentId)>(
                """
                with closed as (
                  update call_offers set status = 'EXPIRED', responded_at = @now
                   where call_id = any(@ids) and status = 'PENDING'
                  returning call_id, agent_id)
                insert into call_events (call_id, agent_id, type, payload, at)
                select call_id, agent_id, 'offer.expired', '{}'::jsonb, @now from closed
                returning call_id, agent_id
                """,
                new { ids, now }, tx)).ToList();
            await conn.ExecuteAsync(
                "insert into call_events (call_id, type, payload, at) select unnest(@ids), 'call.unanswered', '{}'::jsonb, @now",
                new { ids, now }, tx);

            return Result<IReadOnlyList<ExpiredCall>>.Ok(ids
                .Select(id => new ExpiredCall(id, expired.Where(o => o.CallId == id).Select(o => o.AgentId).ToList(), now))
                .ToList());
        }, ct);
        return result.Value ?? []; // RETRY_EXHAUSTED: the next sweep tick tries again
    }

    public async Task AppendEventsAsync(IReadOnlyList<DomainEvent> events, CancellationToken ct)
    {
        var rows = events.Where(e => e.CallId is not null)
            .Select(e => new { callId = e.CallId, agentId = e.AgentId, type = e.Type, payload = Json(e.Data), at = e.At });
        await using var conn = await db.DataSource.OpenConnectionAsync(ct);
        await conn.ExecuteAsync(
            "insert into call_events (call_id, agent_id, type, payload, at) values (@callId, @agentId, @type, @payload::jsonb, @at)", rows);
    }

    // Dapper row (snake_case columns map to these properties)
    private sealed class CallRow
    {
        public Guid Id { get; init; } = default!;
        public string ProviderCallId { get; init; } = default!;
        public string FromNumber { get; init; } = default!;
        public string CampaignId { get; init; } = default!;
        public string Product { get; init; } = default!;
        public string Status { get; init; } = default!;
        public string? AssignedAgentId { get; init; } = default!;
        public DateTime ReceivedAt { get; init; } = default!;
        public DateTime? RingingAt { get; init; } = default!;
        public DateTime? AssignedAt { get; init; } = default!;
        public DateTime? EndedAt { get; init; } = default!;
        public string? EndReason { get; init; } = default!;
        public int? ProviderConnectMs { get; init; } = default!;
    }

    private const string CallColumns =
        "id, provider_call_id, from_number, campaign_id, product, status, assigned_agent_id, received_at, ringing_at, assigned_at, ended_at, end_reason, provider_connect_ms";

    private static CallDto ToDto(CallRow r, IReadOnlyList<OfferDto>? offers = null)
    {
        var ringStart = Utc(r.RingingAt);
        var ringEnd = Utc(r.AssignedAt) ?? Utc(r.EndedAt);
        return new CallDto(r.Id, r.ProviderCallId, r.FromNumber, r.CampaignId, r.Product, Enum.Parse<CallStatus>(r.Status), r.AssignedAgentId,
            Utc(r.ReceivedAt), ringStart, Utc(r.AssignedAt), Utc(r.EndedAt), r.EndReason,
            r.AssignedAt is null ? null : (Utc(r.AssignedAt.Value) - Utc(r.ReceivedAt)).TotalMilliseconds,
            ringStart is null || ringEnd is null ? null : (ringEnd.Value - ringStart.Value).TotalMilliseconds,
            r.ProviderConnectMs, offers);
    }

    // Dapper row (snake_case columns map to these properties)
    private sealed class OfferRow
    {
        public long Id { get; init; } = default!;
        public Guid CallId { get; init; } = default!;
        public string AgentId { get; init; } = default!;
        public string Status { get; init; } = default!;
        public DateTime OfferedAt { get; init; } = default!;
        public DateTime? RespondedAt { get; init; } = default!;
    }

    public async Task<CallDto?> GetCallAsync(Guid callId, CancellationToken ct)
    {
        await using var conn = await db.DataSource.OpenConnectionAsync(ct);
        var row = await conn.QuerySingleOrDefaultAsync<CallRow>($"select {CallColumns} from calls where id = @callId", new { callId });
        if (row is null) return null;
        var offers = await conn.QueryAsync<OfferRow>(
            "select id, call_id, agent_id, status, offered_at, responded_at from call_offers where call_id = @callId order by id", new { callId });
        return ToDto(row, offers.Select(o => new OfferDto(o.Id, o.CallId, o.AgentId, Enum.Parse<OfferStatus>(o.Status), Utc(o.OfferedAt), Utc(o.RespondedAt))).ToList());
    }

    public async Task<IReadOnlyList<CallDto>> ListCallsAsync(CallQuery q, CancellationToken ct)
    {
        await using var conn = await db.DataSource.OpenConnectionAsync(ct);
        var rows = await conn.QueryAsync<CallRow>(
            $"""
            select {CallColumns} from calls
             where (@status::text is null or status = @status::text) and (@campaignId::text is null or campaign_id = @campaignId::text)
             order by received_at desc, id desc
             limit @limit
            """,
            new { status = q.Status?.ToString(), campaignId = q.CampaignId, limit = Math.Clamp(q.Limit, 1, 1000) });
        return rows.Select(r => ToDto(r)).ToList();
    }

    // Dapper row (snake_case columns map to these properties)
    private sealed class EventRow
    {
        public long Id { get; init; } = default!;
        public Guid CallId { get; init; } = default!;
        public string? AgentId { get; init; } = default!;
        public string Type { get; init; } = default!;
        public DateTime At { get; init; } = default!;
        public string Payload { get; init; } = default!;
    }

    public async Task<IReadOnlyList<CallEventDto>> GetEventsAsync(Guid callId, CancellationToken ct)
    {
        await using var conn = await db.DataSource.OpenConnectionAsync(ct);
        var rows = await conn.QueryAsync<EventRow>(
            "select id, call_id, agent_id, type, at, payload::text as payload from call_events where call_id = @callId order by id", new { callId });
        return rows.Select(r => new CallEventDto(r.Id, r.CallId, r.AgentId, r.Type, Utc(r.At), JsonDocument.Parse(r.Payload).RootElement.Clone())).ToList();
    }

    // Dapper row (snake_case columns map to these properties)
    private sealed class MetricsRow
    {
        public long Incoming { get; init; } = default!;
        public long Ringing { get; init; } = default!;
        public long Assigned { get; init; } = default!;
        public long Unanswered { get; init; } = default!;
        public long NoAgent { get; init; } = default!;
        public long Abandoned { get; init; } = default!;
        public long AgentsAvailable { get; init; } = default!;
        public long AgentsBusy { get; init; } = default!;
        public long AgentsOffline { get; init; } = default!;
        public long StaleAgents { get; init; } = default!;
        public double? AvgMs { get; init; } = default!;
        public double? P50Ms { get; init; } = default!;
        public double? P95Ms { get; init; } = default!;
        public double? P99Ms { get; init; } = default!;
        public long Offers { get; init; } = default!;
        public long OfferedCalls { get; init; } = default!;
        public long LostClaims { get; init; } = default!;
    }

    public async Task<MetricsDto> GetMetricsAsync(CancellationToken ct)
    {
        var staleCutoff = clock.UtcNow - options.HeartbeatTtl;
        await using var conn = await db.DataSource.OpenConnectionAsync(ct);
        var m = await conn.QuerySingleAsync<MetricsRow>(
            $"""
            with ms as (select extract(epoch from assigned_at - received_at) * 1000 as v from calls where assigned_at is not null)
            select
              (select count(*) from calls) as incoming,
              (select count(*) from calls where status = 'RINGING') as ringing,
              (select count(*) from calls where assigned_at is not null) as assigned,
              (select count(*) from calls where status = 'UNANSWERED') as unanswered,
              (select count(*) from calls where status = 'NO_AGENT_AVAILABLE') as no_agent,
              (select count(*) from calls where status = 'ABANDONED') as abandoned,
              (select count(*) from agents where status = 'AVAILABLE') as agents_available,
              (select count(*) from agents where status = 'BUSY') as agents_busy,
              (select count(*) from agents where status = 'OFFLINE') as agents_offline,
              (select count(*) from agents where status = 'BUSY' and current_call_id is not null and last_seen_at <= @staleCutoff) as stale_agents,
              (select avg(v)::float8 from ms) as avg_ms,
              (select percentile_cont(0.50) within group (order by v)::float8 from ms) as p50_ms,
              (select percentile_cont(0.95) within group (order by v)::float8 from ms) as p95_ms,
              (select percentile_cont(0.99) within group (order by v)::float8 from ms) as p99_ms,
              (select count(*) from call_offers) as offers,
              (select count(*) from calls where ringing_at is not null) as offered_calls,
              (select count(*) from call_events where type = '{ClaimLost}') as lost_claims
            """,
            new { staleCutoff });
        return new MetricsDto(
            (int)m.Incoming, (int)m.Ringing, (int)m.Assigned, (int)m.Unanswered, (int)m.NoAgent, (int)m.Abandoned,
            (int)m.AgentsAvailable, (int)m.AgentsBusy, (int)m.AgentsOffline,
            m.AvgMs, m.P50Ms, m.P95Ms, m.P99Ms,
            m.OfferedCalls == 0 ? null : (double)m.Offers / m.OfferedCalls,
            (int)m.LostClaims,
            m.Incoming == 0 ? null : (double)m.Abandoned / m.Incoming,
            (int)m.StaleAgents, db.TransactionRetries);
    }
}
