using Dapper;
using Dispatch.Application;
using Dispatch.Domain;
using Npgsql;
using static Dispatch.Infrastructure.Postgres.Shared;

namespace Dispatch.Infrastructure.Postgres;

/// <summary>Campaigns, agents, presence and the agent sweeps. Same lock order as the claims: agent -> call -> offers by id.</summary>
public sealed class PgAgentRepository(PostgresDb db, IClock clock, DispatchOptions options) : IAgentRepository
{
    public Task<Result<CampaignDto>> CreateCampaignAsync(CreateCampaignCommand c, CancellationToken ct) =>
        db.InTransactionAsync(async (conn, tx) =>
        {
            // idempotent: creating an existing campaign returns it (simulator reruns)
            await conn.ExecuteAsync("insert into campaigns (id, name) values (@Id, @Name) on conflict (id) do nothing", c, tx);
            var row = await conn.QuerySingleAsync<(string Id, string Name)>("select id, name from campaigns where id = @Id", c, tx);
            return Result<CampaignDto>.Ok(new(row.Id, row.Name));
        }, ct);

    public async Task<IReadOnlyList<CampaignDto>> ListCampaignsAsync(CancellationToken ct)
    {
        await using var conn = await db.DataSource.OpenConnectionAsync(ct);
        var rows = await conn.QueryAsync<(string Id, string Name)>("select id, name from campaigns order by id");
        return rows.Select(r => new CampaignDto(r.Id, r.Name)).ToList();
    }

    public async Task<Result<AgentDto>> RegisterAgentAsync(RegisterAgentCommand c, CancellationToken ct)
    {
        var id = string.IsNullOrWhiteSpace(c.Id) ? $"AGT-{Guid.NewGuid():N}"[..12] : c.Id;
        var created = await db.InTransactionAsync(async (conn, tx) =>
        {
            var campaigns = c.Campaigns.Distinct().ToArray();
            var known = await conn.ExecuteScalarAsync<int>("select count(*) from campaigns where id = any(@campaigns)", new { campaigns }, tx);
            if (known != campaigns.Length) return Result<string>.Fail(ErrorCodes.NotFound, "One or more campaigns do not exist.");

            var inserted = await conn.ExecuteAsync(
                """
                insert into agents (id, name, status, profile, created_at)
                values (@id, @Name, 'OFFLINE', @profile::jsonb, @now)
                on conflict (id) do nothing
                """,
                new { id, c.Name, profile = c.Profile?.GetRawText() ?? "{}", now = clock.UtcNow }, tx);
            if (inserted == 0) return Result<string>.Fail(ErrorCodes.ValidationError, $"Agent {id} already exists.");

            await conn.ExecuteAsync("insert into agent_campaigns (agent_id, campaign_id) select @id, unnest(@campaigns)", new { id, campaigns }, tx);
            await conn.ExecuteAsync("insert into agent_products (agent_id, product) select @id, unnest(@products)",
                new { id, products = c.Products.Distinct().ToArray() }, tx);
            return Result<string>.Ok(id);
        }, ct);
        if (!created.IsSuccess) return Result<AgentDto>.Fail(created.Error!);
        return Result<AgentDto>.Ok((await LoadAgentsAsync(id, ct)).Single());
    }

    public Task<IReadOnlyList<AgentDto>> ListAgentsAsync(CancellationToken ct) => LoadAgentsAsync(null, ct);

    // Dapper row (snake_case columns map to these properties)
    private sealed class AgentRow
    {
        public string Id { get; init; } = default!;
        public string Name { get; init; } = default!;
        public string Status { get; init; } = default!;
        public string[] Campaigns { get; init; } = default!;
        public string[] Products { get; init; } = default!;
        public Guid? CurrentCallId { get; init; } = default!;
        public DateTime? LastSeenAt { get; init; } = default!;
        public long OffersReceived { get; init; } = default!;
        public long CallsAccepted { get; init; } = default!;
    }

    private async Task<IReadOnlyList<AgentDto>> LoadAgentsAsync(string? agentId, CancellationToken ct)
    {
        await using var conn = await db.DataSource.OpenConnectionAsync(ct);
        var rows = await conn.QueryAsync<AgentRow>(
            """
            select a.id, a.name, a.status,
                   coalesce((select array_agg(campaign_id order by campaign_id) from agent_campaigns where agent_id = a.id), '{}') as campaigns,
                   coalesce((select array_agg(product order by product) from agent_products where agent_id = a.id), '{}') as products,
                   a.current_call_id, a.last_seen_at,
                   (select count(*) from call_offers o where o.agent_id = a.id) as offers_received,
                   (select count(*) from call_offers o where o.agent_id = a.id and o.status = 'ACCEPTED') as calls_accepted
              from agents a
             where @agentId::text is null or a.id = @agentId::text
             order by a.id
            """,
            new { agentId });
        return rows.Select(r => new AgentDto(r.Id, r.Name, Enum.Parse<AgentStatus>(r.Status), r.Campaigns, r.Products,
            r.CurrentCallId, Utc(r.LastSeenAt), (int)r.OffersReceived, (int)r.CallsAccepted)).ToList();
    }

    public Task<Result<AgentStatusChanged>> SetStatusAsync(SetAgentStatusCommand c, CancellationToken ct) =>
        db.InTransactionAsync(async (conn, tx) =>
        {
            var agent = await conn.QuerySingleOrDefaultAsync<(string Status, Guid? CurrentCallId)>(
                "select status, current_call_id from agents where id = @AgentId for no key update", c, tx);
            if (agent == default) return Result<AgentStatusChanged>.Fail(ErrorCodes.NotFound, $"Agent {c.AgentId} not found.");

            // BUSY with a call belongs to the system: only completing/reaping the call releases it
            if (agent.CurrentCallId is not null)
                return Result<AgentStatusChanged>.Fail(ErrorCodes.InvalidTransition, $"Agent {c.AgentId} is on call {agent.CurrentCallId}.");

            var now = clock.UtcNow; // after the agent lock
            // AVAILABLE also refreshes presence so the agent is eligible immediately
            await conn.ExecuteAsync(
                """
                update agents set status = @status,
                       last_seen_at = case when @status = 'AVAILABLE' then greatest(coalesce(last_seen_at, @now), @now) else last_seen_at end
                 where id = @AgentId
                """,
                new { c.AgentId, status = c.Status.ToString(), now }, tx);

            if (c.Status == AgentStatus.AVAILABLE)
                return Result<AgentStatusChanged>.Ok(new(c.AgentId, c.Status, null, [],
                    await OfferRingingCallsAsync(conn, tx, c.AgentId, now, options.HeartbeatTtl)));
            var expired = await ClosePendingOffersAsync(conn, tx, null, c.AgentId, OfferStatus.EXPIRED, EventTypes.OfferExpired, now);
            return Result<AgentStatusChanged>.Ok(new(c.AgentId, c.Status, null, expired.Select(o => o.CallId).ToList()));
        }, ct);

    public async Task<Result<Unit>> HeartbeatAsync(HeartbeatCommand c, CancellationToken ct)
    {
        // presence only: never changes status; GREATEST so a delayed heartbeat cannot move the clock back
        await using var conn = await db.DataSource.OpenConnectionAsync(ct);
        var updated = await conn.ExecuteAsync(
            "update agents set last_seen_at = greatest(coalesce(last_seen_at, @now), @now) where id = @AgentId",
            new { c.AgentId, now = clock.UtcNow });
        return updated == 0 ? Result<Unit>.Fail(ErrorCodes.NotFound, $"Agent {c.AgentId} not found.") : Result<Unit>.Ok(default);
    }

    public async Task<IReadOnlyList<AgentStatusChanged>> MarkStaleAgentsOfflineAsync(CancellationToken ct)
    {
        var changes = new List<AgentStatusChanged>();
        foreach (var agentId in await CandidatesAsync(
                     "select id from agents where status = 'AVAILABLE' and (last_seen_at is null or last_seen_at <= @cutoff) order by id",
                     options.HeartbeatTtl, ct))
        {
            // one transaction per agent; staleness is re-checked under the lock with a fresh clock
            var result = await db.InTransactionAsync(async (conn, tx) =>
            {
                var cutoff = clock.UtcNow - options.HeartbeatTtl;
                var locked = await conn.ExecuteScalarAsync<string?>(
                    """
                    select id from agents
                     where id = @agentId and status = 'AVAILABLE' and (last_seen_at is null or last_seen_at <= @cutoff)
                       for no key update
                    """,
                    new { agentId, cutoff }, tx);
                if (locked is null) return Result<AgentStatusChanged?>.Ok(null); // heartbeat or manual change in between

                var now = clock.UtcNow;
                await conn.ExecuteAsync("update agents set status = 'OFFLINE' where id = @agentId", new { agentId }, tx);
                var expired = await ClosePendingOffersAsync(conn, tx, null, agentId, OfferStatus.EXPIRED, EventTypes.OfferExpired, now);
                return Result<AgentStatusChanged?>.Ok(new(agentId, AgentStatus.OFFLINE, null, expired.Select(o => o.CallId).ToList()));
            }, ct);
            if (result.Value is { } change) changes.Add(change);
        }
        return changes;
    }

    public async Task<IReadOnlyList<ReapedCall>> ReapStaleAssignedAsync(CancellationToken ct)
    {
        var reaped = new List<ReapedCall>();
        await using (var conn = await db.DataSource.OpenConnectionAsync(ct))
        {
            var candidates = await conn.QueryAsync<Guid>(
                """
                select c.id from calls c join agents a on a.id = c.assigned_agent_id
                 where c.status = 'ASSIGNED' and a.last_seen_at <= @cutoff
                 order by c.id
                """,
                new { cutoff = clock.UtcNow - options.AssignedGrace });
            foreach (var callId in candidates)
            {
                var result = await db.InTransactionAsync((c, tx) => EndAssignedAsync(c, tx, clock, callId, null,
                    CallStatus.FAILED, "agent_lost", AgentStatus.OFFLINE, EventTypes.CallFailed, options.AssignedGrace, options.HeartbeatTtl), ct);
                if (result.Value is { Changed: true } ended) reaped.Add(new ReapedCall(callId, ended.AgentId!, ended.EndedAt!.Value));
            }
        }
        return reaped;
    }

    private async Task<IReadOnlyList<string>> CandidatesAsync(string sql, TimeSpan age, CancellationToken ct)
    {
        await using var conn = await db.DataSource.OpenConnectionAsync(ct);
        return (await conn.QueryAsync<string>(sql, new { cutoff = clock.UtcNow - age })).ToList();
    }

    public async Task<AgentSnapshotDto?> GetSnapshotAsync(string agentId, CancellationToken ct)
    {
        var agent = (await LoadAgentsAsync(agentId, ct)).SingleOrDefault();
        if (agent is null) return null;
        await using var conn = await db.DataSource.OpenConnectionAsync(ct);
        var offers = await conn.QueryAsync<(Guid CallId, string CampaignId, string Product, string From, DateTime RingExpiresAt)>(
            """
            select c.id, c.campaign_id, c.product, c.from_number, c.ring_expires_at
              from call_offers o join calls c on c.id = o.call_id
             where o.agent_id = @agentId and o.status = 'PENDING' and c.status = 'RINGING'
             order by o.id
            """,
            new { agentId });
        return new AgentSnapshotDto(agent, offers.Select(o => new OfferNotice(o.CallId, o.CampaignId, o.Product, o.From, Utc(o.RingExpiresAt))).ToList());
    }
}
