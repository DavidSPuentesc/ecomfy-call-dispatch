using Dispatch.Application;
using Dispatch.Domain;

namespace Dispatch.Tests.Support;

// Single-threaded lifecycle fake; PostgreSQL locking is verified by integration tests.
public sealed class InMemoryRepositories(FakeClock clock) : ICallRepository, IAgentRepository
{
    public Dictionary<Guid, CallDto> Calls { get; } = [];
    public Dictionary<string, AgentDto> Agents { get; } = [];
    public Dictionary<string, CampaignDto> Campaigns { get; } = [];
    public List<OfferDto> Offers { get; } = [];
    public bool Committed { get; private set; }
    public DispatchError? Failure { get; set; }
    public TaskCompletionSource? BeforeCommit { get; set; }
    public TaskCompletionSource? ContinueCommit { get; set; }
    public Action? AfterCommit { get; set; }
    public bool FailReads { get; set; }
    private readonly Dictionary<(string, string), Guid> _providerCalls = [];
    private long _offerId;
    private static Task<Result<T>> Ok<T>(T value) => Task.FromResult(Result<T>.Ok(value));
    private static Task<Result<T>> Fail<T>(string code) => Task.FromResult(Result<T>.Fail(code, code));

    public async Task<Result<ReceiveCallResult>> ReceiveCallAsync(ReceiveCallCommand command, DateTimeOffset receivedAt, CancellationToken ct)
    {
        Committed = false;
        if (Failure is { } error) return Result<ReceiveCallResult>.Fail(error);
        if (_providerCalls.TryGetValue((command.Provider, command.ProviderCallId), out var existing))
            return Result<ReceiveCallResult>.Ok(new(existing, Calls[existing].Status, true, null, []));
        BeforeCommit?.TrySetResult();
        if (ContinueCommit is { } barrier) await barrier.Task.WaitAsync(ct);
        var now = clock.UtcNow;
        var agents = Agents.Values.Where(a => a.Status == AgentStatus.AVAILABLE && a.CurrentCallId is null &&
            a.LastSeenAt > now.AddSeconds(-15) && a.Campaigns.Contains(command.CampaignId) && a.Products.Contains(command.Product)).Select(a => a.Id).ToArray();
        var id = Guid.NewGuid();
        var status = agents.Length == 0 ? CallStatus.NO_AGENT_AVAILABLE : CallStatus.RINGING;
        Calls[id] = new(id, command.ProviderCallId, command.From, command.CampaignId, command.Product, status, null,
            receivedAt, status == CallStatus.RINGING ? now : null, null, status == CallStatus.NO_AGENT_AVAILABLE ? now : null, null, null, null, command.ProviderConnectMs);
        _providerCalls[(command.Provider, command.ProviderCallId)] = id;
        foreach (var agent in agents) Offers.Add(new(++_offerId, id, agent, OfferStatus.PENDING, now, null));
        Committed = true;
        AfterCommit?.Invoke();
        return Result<ReceiveCallResult>.Ok(new(id, status, false, agents.Length == 0 ? null : now.AddSeconds(30), agents));
    }

    public Task<IReadOnlyList<ExpiredCall>> ExpireRingingAsync(CancellationToken ct)
    {
        var expired = new List<ExpiredCall>();
        foreach (var call in Calls.Values.ToArray())
        {
            if (call.Status != CallStatus.RINGING || call.RingingAt!.Value.AddSeconds(30) > clock.UtcNow) continue;
            var agents = ChangeOffers(call.Id, OfferStatus.EXPIRED);
            Calls[call.Id] = call with { Status = CallStatus.UNANSWERED, EndedAt = clock.UtcNow };
            expired.Add(new(call.Id, agents, clock.UtcNow));
        }
        return Task.FromResult<IReadOnlyList<ExpiredCall>>(expired);
    }

    private string[] ChangeOffers(Guid id, OfferStatus status)
    {
        var agents = Offers.Where(o => o.CallId == id && o.Status == OfferStatus.PENDING).Select(o => o.AgentId).ToArray();
        for (var i = 0; i < Offers.Count; i++)
            if (Offers[i].CallId == id && Offers[i].Status == OfferStatus.PENDING)
                Offers[i] = Offers[i] with { Status = status, RespondedAt = clock.UtcNow };
        return agents;
    }

    public Task<Result<CallEndedResult>> HangupAsync(HangupCommand command, CancellationToken ct)
    {
        if (!_providerCalls.TryGetValue((command.Provider, command.ProviderCallId), out var id)) return Fail<CallEndedResult>(ErrorCodes.NotFound);
        return End(id, null, true);
    }

    public Task<Result<CallEndedResult>> CompleteAsync(CompleteCallCommand command, CancellationToken ct) => End(command.CallId, command.AgentId, false);
    public Task<Result<CallEndedResult>> CompleteByProviderAsync(ProviderCompletedCommand command, CancellationToken ct)
    {
        if (!_providerCalls.TryGetValue((command.Provider, command.ProviderCallId), out var id)) return Fail<CallEndedResult>(ErrorCodes.NotFound);
        return End(id, null, false);
    }

    private Task<Result<CallEndedResult>> End(Guid id, string? agent, bool hangup)
    {
        if (!Calls.TryGetValue(id, out var call)) return Fail<CallEndedResult>(ErrorCodes.NotFound);
        if (call.Status is not (CallStatus.RINGING or CallStatus.ASSIGNED)) return Ok(new CallEndedResult(id, call.Status, false, null, [], call.EndedAt));
        if (!hangup && (call.Status != CallStatus.ASSIGNED || (agent is not null && call.AssignedAgentId != agent))) return Fail<CallEndedResult>(ErrorCodes.InvalidTransition);
        var status = call.Status == CallStatus.RINGING ? CallStatus.ABANDONED : CallStatus.COMPLETED;
        var cancelled = ChangeOffers(id, OfferStatus.CANCELLED);
        string? freed = null;
        if (call.AssignedAgentId is { } owner && Agents[owner].CurrentCallId == id)
        {
            Agents[owner] = Agents[owner] with { Status = AgentStatus.AVAILABLE, CurrentCallId = null };
            freed = owner;
        }
        Calls[id] = call with { Status = status, EndedAt = clock.UtcNow };
        return Ok(new CallEndedResult(id, status, true, freed, cancelled, clock.UtcNow));
    }

    public Task<Result<AcceptOfferResult>> AcceptOfferAsync(AcceptOfferCommand command, DateTimeOffset requestedAt, CancellationToken ct)
    {
        if (!Agents.TryGetValue(command.AgentId, out var agent) || agent.Status != AgentStatus.AVAILABLE || agent.LastSeenAt <= clock.UtcNow.AddSeconds(-15)) return Fail<AcceptOfferResult>(ErrorCodes.AgentNotAvailable);
        if (!Calls.TryGetValue(command.CallId, out var call)) return Fail<AcceptOfferResult>(ErrorCodes.NotFound);
        if (call.Status == CallStatus.ASSIGNED) return Fail<AcceptOfferResult>(ErrorCodes.AlreadyTaken);
        if (call.Status != CallStatus.RINGING || call.RingingAt!.Value.AddSeconds(30) <= clock.UtcNow) return Fail<AcceptOfferResult>(ErrorCodes.CallExpired);
        var index = Offers.FindIndex(o => o.CallId == call.Id && o.AgentId == agent.Id && o.Status == OfferStatus.PENDING);
        if (index < 0) return Fail<AcceptOfferResult>(ErrorCodes.OfferNotPending);
        Offers[index] = Offers[index] with { Status = OfferStatus.ACCEPTED, RespondedAt = clock.UtcNow };
        var losers = ChangeOffers(call.Id, OfferStatus.CANCELLED);
        var others = Offers.Where(o => o.AgentId == agent.Id && o.Status == OfferStatus.PENDING).Select(o => o.CallId).ToArray();
        for (var i = 0; i < Offers.Count; i++)
            if (Offers[i].AgentId == agent.Id && Offers[i].Status == OfferStatus.PENDING) Offers[i] = Offers[i] with { Status = OfferStatus.CANCELLED, RespondedAt = clock.UtcNow };
        Calls[call.Id] = call with { Status = CallStatus.ASSIGNED, AssignedAgentId = agent.Id, AssignedAt = clock.UtcNow };
        Agents[agent.Id] = agent with { Status = AgentStatus.BUSY, CurrentCallId = call.Id };
        return Ok(new AcceptOfferResult(call.Id, agent.Id, CallStatus.ASSIGNED, clock.UtcNow, losers, others));
    }
    public Task<Result<RejectOfferResult>> RejectOfferAsync(RejectOfferCommand command, CancellationToken ct)
    {
        var index = Offers.FindIndex(o => o.CallId == command.CallId && o.AgentId == command.AgentId && o.Status == OfferStatus.PENDING);
        if (index < 0) return Fail<RejectOfferResult>(ErrorCodes.OfferNotPending);
        Offers[index] = Offers[index] with { Status = OfferStatus.REJECTED, RespondedAt = clock.UtcNow };
        return Ok(new RejectOfferResult(command.CallId, command.AgentId, clock.UtcNow));
    }
    public Task<Result<Unit>> AckOfferAsync(AckOfferCommand command, CancellationToken ct)
    {
        return Offers.Any(o => o.CallId == command.CallId && o.AgentId == command.AgentId) ? Ok(new Unit()) : Fail<Unit>(ErrorCodes.OfferNotPending);
    }
    public Task<CallDto?> GetCallAsync(Guid callId, CancellationToken ct)
    {
        if (FailReads) throw new InvalidOperationException("Simulated read failure.");
        return Task.FromResult(Calls.GetValueOrDefault(callId));
    }
    public Task<IReadOnlyList<CallDto>> ListCallsAsync(CallQuery query, CancellationToken ct)
    {
        return Task.FromResult<IReadOnlyList<CallDto>>(Calls.Values.Where(c => query.Status is null || c.Status == query.Status).Where(c => query.CampaignId is null || c.CampaignId == query.CampaignId).OrderByDescending(c => c.ReceivedAt).Take(query.Limit).ToArray());
    }
    public Task<IReadOnlyList<CallEventDto>> GetEventsAsync(Guid callId, CancellationToken ct)
    {
        return Task.FromResult<IReadOnlyList<CallEventDto>>([]);
    }
    public Task<MetricsDto> GetMetricsAsync(CancellationToken ct)
    {
        throw new NotSupportedException("Read model not needed by lifecycle tests.");
    }
    public Task<Result<CampaignDto>> CreateCampaignAsync(CreateCampaignCommand command, CancellationToken ct)
    {
        var value = new CampaignDto(command.Id, command.Name); Campaigns.Add(value.Id, value); return Ok(value);
    }
    public Task<IReadOnlyList<CampaignDto>> ListCampaignsAsync(CancellationToken ct)
    {
        return Task.FromResult<IReadOnlyList<CampaignDto>>(Campaigns.Values.ToArray());
    }
    public Task<Result<AgentDto>> RegisterAgentAsync(RegisterAgentCommand command, CancellationToken ct)
    {
        var value = new AgentDto(command.Id ?? Guid.NewGuid().ToString(), command.Name, AgentStatus.OFFLINE, command.Campaigns, command.Products, null, null, 0, 0); Agents.Add(value.Id, value); return Ok(value);
    }
    public Task<IReadOnlyList<AgentDto>> ListAgentsAsync(CancellationToken ct)
    {
        return Task.FromResult<IReadOnlyList<AgentDto>>(Agents.Values.ToArray());
    }
    public Task<Result<AgentStatusChanged>> SetStatusAsync(SetAgentStatusCommand command, CancellationToken ct)
    {
        if (!Agents.TryGetValue(command.AgentId, out var agent)) return Fail<AgentStatusChanged>(ErrorCodes.NotFound);
        if (agent.CurrentCallId is not null) return Fail<AgentStatusChanged>(ErrorCodes.InvalidTransition);
        Agents[agent.Id] = agent with { Status = command.Status, LastSeenAt = command.Status == AgentStatus.AVAILABLE ? clock.UtcNow : agent.LastSeenAt };
        var ids = command.Status == AgentStatus.AVAILABLE ? Array.Empty<Guid>() : Offers.Where(o => o.AgentId == agent.Id && o.Status == OfferStatus.PENDING).Select(o => o.CallId).ToArray();
        for (var i = 0; i < Offers.Count; i++) if (Offers[i].AgentId == agent.Id && Offers[i].Status == OfferStatus.PENDING && command.Status != AgentStatus.AVAILABLE) Offers[i] = Offers[i] with { Status = OfferStatus.EXPIRED, RespondedAt = clock.UtcNow };
        return Ok(new AgentStatusChanged(agent.Id, command.Status, null, ids));
    }
    public Task<Result<Unit>> HeartbeatAsync(HeartbeatCommand command, CancellationToken ct)
    {
        if (!Agents.TryGetValue(command.AgentId, out var agent)) return Fail<Unit>(ErrorCodes.NotFound);
        Agents[agent.Id] = agent with { LastSeenAt = agent.LastSeenAt > clock.UtcNow ? agent.LastSeenAt : clock.UtcNow }; return Ok(new Unit());
    }
    public Task<IReadOnlyList<AgentStatusChanged>> MarkStaleAgentsOfflineAsync(CancellationToken ct)
    {
        var changed = new List<AgentStatusChanged>();
        foreach (var agent in Agents.Values.ToArray())
        {
            if (agent.Status != AgentStatus.AVAILABLE || agent.LastSeenAt > clock.UtcNow.AddSeconds(-15)) continue;
            var ids = Offers.Where(o => o.AgentId == agent.Id && o.Status == OfferStatus.PENDING).Select(o => o.CallId).ToArray();
            for (var i = 0; i < Offers.Count; i++)
                if (Offers[i].AgentId == agent.Id && Offers[i].Status == OfferStatus.PENDING)
                    Offers[i] = Offers[i] with { Status = OfferStatus.EXPIRED, RespondedAt = clock.UtcNow };
            Agents[agent.Id] = agent with { Status = AgentStatus.OFFLINE };
            changed.Add(new(agent.Id, AgentStatus.OFFLINE, null, ids));
        }
        return Task.FromResult<IReadOnlyList<AgentStatusChanged>>(changed);
    }
    public Task<IReadOnlyList<ReapedCall>> ReapStaleAssignedAsync(CancellationToken ct)
    {
        var reaped = new List<ReapedCall>();
        foreach (var call in Calls.Values.ToArray())
        {
            if (call.Status != CallStatus.ASSIGNED || call.AssignedAgentId is not { } id) continue;
            var agent = Agents[id];
            if (agent.LastSeenAt > clock.UtcNow.AddSeconds(-60)) continue;
            Calls[call.Id] = call with { Status = CallStatus.FAILED, EndedAt = clock.UtcNow };
            if (agent.CurrentCallId == call.Id) Agents[id] = agent with { Status = AgentStatus.OFFLINE, CurrentCallId = null };
            reaped.Add(new(call.Id, id, clock.UtcNow));
        }
        return Task.FromResult<IReadOnlyList<ReapedCall>>(reaped);
    }
    public Task<AgentSnapshotDto?> GetSnapshotAsync(string agentId, CancellationToken ct)
    {
        return Task.FromResult<AgentSnapshotDto?>(Agents.TryGetValue(agentId, out var agent) ? new(agent, []) : null);
    }
    public Task AppendEventsAsync(IReadOnlyList<DomainEvent> events, CancellationToken ct) => Task.CompletedTask;
}
