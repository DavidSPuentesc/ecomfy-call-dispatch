using Dispatch.Domain;

namespace Dispatch.Application;

/// <summary>The only source of time. Business code never calls DateTime(Offset).UtcNow or SQL now().</summary>
public interface IClock
{
    DateTimeOffset UtcNow { get; }

    /// <summary>Monotonic elapsed time from an arbitrary origin; use it for durations, never as a timestamp.</summary>
    TimeSpan Monotonic();
}

/// <summary>
/// Atomic operations on calls and offers. Each mutating method is ONE database transaction
/// (lock order agent -> call -> offers by id) and reads @now from IClock after taking its locks.
/// Entry timestamps (t0, t5) are passed in because they are measurements, not decisions.
/// </summary>
public interface ICallRepository
{
    Task<Result<ReceiveCallResult>> ReceiveCallAsync(ReceiveCallCommand command, DateTimeOffset receivedAt, CancellationToken ct);
    Task<Result<AcceptOfferResult>> AcceptOfferAsync(AcceptOfferCommand command, DateTimeOffset requestedAt, CancellationToken ct);
    Task<Result<RejectOfferResult>> RejectOfferAsync(RejectOfferCommand command, CancellationToken ct);
    Task<Result<Unit>> AckOfferAsync(AckOfferCommand command, CancellationToken ct);
    Task<Result<CallEndedResult>> HangupAsync(HangupCommand command, CancellationToken ct);
    Task<Result<CallEndedResult>> CompleteAsync(CompleteCallCommand command, CancellationToken ct);
    Task<Result<CallEndedResult>> CompleteByProviderAsync(ProviderCompletedCommand command, CancellationToken ct);

    /// <summary>Sweep: RINGING calls with ring_expires_at &lt;= now become UNANSWERED, their offers EXPIRED.</summary>
    Task<IReadOnlyList<ExpiredCall>> ExpireRingingAsync(CancellationToken ct);

    /// <summary>Appends measurement events that happen after commit (offer.sent, assigned.emitted). Not a state change.</summary>
    Task AppendEventsAsync(IReadOnlyList<DomainEvent> events, CancellationToken ct);

    Task<CallDto?> GetCallAsync(Guid callId, CancellationToken ct);
    Task<IReadOnlyList<CallDto>> ListCallsAsync(CallQuery query, CancellationToken ct);
    Task<IReadOnlyList<CallEventDto>> GetEventsAsync(Guid callId, CancellationToken ct);
    Task<MetricsDto> GetMetricsAsync(CancellationToken ct);
}

/// <summary>Campaigns, agents, presence and the agent sweeps. Same transaction and lock rules as ICallRepository.</summary>
public interface IAgentRepository
{
    Task<Result<CampaignDto>> CreateCampaignAsync(CreateCampaignCommand command, CancellationToken ct);
    Task<IReadOnlyList<CampaignDto>> ListCampaignsAsync(CancellationToken ct);
    Task<Result<AgentDto>> RegisterAgentAsync(RegisterAgentCommand command, CancellationToken ct);
    Task<IReadOnlyList<AgentDto>> ListAgentsAsync(CancellationToken ct);
    Task<Result<AgentStatusChanged>> SetStatusAsync(SetAgentStatusCommand command, CancellationToken ct);
    Task<Result<Unit>> HeartbeatAsync(HeartbeatCommand command, CancellationToken ct);

    /// <summary>Sweep: AVAILABLE agents past the heartbeat TTL go OFFLINE; their pending offers EXPIRED.</summary>
    Task<IReadOnlyList<AgentStatusChanged>> MarkStaleAgentsOfflineAsync(CancellationToken ct);

    /// <summary>Reaper: ASSIGNED calls whose agent is silent past the grace period become FAILED; agent OFFLINE.</summary>
    Task<IReadOnlyList<ReapedCall>> ReapStaleAssignedAsync(CancellationToken ct);

    Task<AgentSnapshotDto?> GetSnapshotAsync(string agentId, CancellationToken ct);
}

/// <summary>Fans out committed events to SSE subscribers. Called only after a successful commit.</summary>
public interface IEventPublisher
{
    void Publish(DomainEvent domainEvent);
}

/// <summary>Outbound telephony actions. Simulated in the MVP; Twilio/Telnyx would be new adapters.</summary>
public interface ITelephonyProvider
{
    Task RingAgentAsync(string providerCallId, string agentId, CancellationToken ct);
    Task ConnectAsync(string providerCallId, string agentId, CancellationToken ct);
    Task HangupAsync(string providerCallId, CancellationToken ct);
}

/// <summary>Translates one provider's webhook into a provider-neutral event. One implementation per provider.</summary>
public interface IProviderEventMapper
{
    /// <summary>Route segment of /api/webhooks/telephony/{provider}, e.g. "simulated".</summary>
    string Provider { get; }

    /// <summary>Headers are passed so real providers can validate the webhook signature.</summary>
    Result<ProviderEvent> Map(string body, IReadOnlyDictionary<string, string> headers);
}

/// <summary>Any use case: validate, call the repository (one transaction), publish after commit.</summary>
public interface IUseCase<TCommand, TResult>
{
    Task<Result<TResult>> ExecuteAsync(TCommand command, CancellationToken ct);
}
