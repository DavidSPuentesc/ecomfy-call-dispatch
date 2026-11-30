using System.Text.Json;
using Dispatch.Domain;

namespace Dispatch.Application;

// Outputs of the repository transactions: everything the use case needs to publish events after commit.

/// <param name="Duplicate">True when (provider, provider_call_id) already existed; no offers were created.</param>
public sealed record ReceiveCallResult(
    Guid CallId,
    CallStatus Status,
    bool Duplicate,
    DateTimeOffset? RingExpiresAt,
    IReadOnlyList<string> OfferedAgentIds);

/// <param name="LoserAgentIds">Agents whose offer for this call was cancelled (they get call.taken).</param>
/// <param name="OtherCancelledCallIds">The winner's pending offers on other calls, now cancelled.</param>
public sealed record AcceptOfferResult(
    Guid CallId,
    string AgentId,
    CallStatus Status,
    DateTimeOffset AssignedAt,
    IReadOnlyList<string> LoserAgentIds,
    IReadOnlyList<Guid> OtherCancelledCallIds);

public sealed record RejectOfferResult(Guid CallId, string AgentId, DateTimeOffset At);

/// <param name="Changed">False when the call was already terminal (idempotent repeat, nothing touched).</param>
/// <param name="AgentId">The agent freed by this transition, if any.</param>
/// <param name="LateOffers">Calls still ringing that the freed agent was just offered (it joins their ring-all).</param>
public sealed record CallEndedResult(
    Guid CallId,
    CallStatus Status,
    bool Changed,
    string? AgentId,
    IReadOnlyList<string> CancelledOfferAgentIds,
    DateTimeOffset? EndedAt,
    IReadOnlyList<OfferNotice>? LateOffers = null);

public sealed record ExpiredCall(Guid CallId, IReadOnlyList<string> ExpiredOfferAgentIds, DateTimeOffset At);

public sealed record ReapedCall(Guid CallId, string AgentId, DateTimeOffset At);

/// <param name="LateOffers">Calls still ringing that the agent was offered on becoming AVAILABLE.</param>
public sealed record AgentStatusChanged(
    string AgentId,
    AgentStatus Status,
    Guid? CurrentCallId,
    IReadOnlyList<Guid> ExpiredOfferCallIds,
    IReadOnlyList<OfferNotice>? LateOffers = null);

public sealed record ReapResult(IReadOnlyList<AgentStatusChanged> WentOffline, IReadOnlyList<ReapedCall> Reaped);

// Read models (JSON shapes of docs/02-contracts.md, serialized camelCase).

public sealed record CampaignDto(string Id, string Name);

public sealed record AgentDto(
    string Id,
    string Name,
    AgentStatus Status,
    IReadOnlyList<string> Campaigns,
    IReadOnlyList<string> Products,
    Guid? CurrentCallId,
    DateTimeOffset? LastSeenAt,
    int OffersReceived,
    int CallsAccepted);

public sealed record OfferDto(long Id, Guid CallId, string AgentId, OfferStatus Status, DateTimeOffset OfferedAt, DateTimeOffset? RespondedAt);

/// <param name="Offers">Filled by GET /api/calls/{id} only; null in lists.</param>
public sealed record CallDto(
    Guid Id,
    string ProviderCallId,
    string From,
    string CampaignId,
    string Product,
    CallStatus Status,
    string? AssignedAgentId,
    DateTimeOffset ReceivedAt,
    DateTimeOffset? RingingAt,
    DateTimeOffset? AssignedAt,
    DateTimeOffset? EndedAt,
    string? EndReason,
    double? AssignmentMs,
    double? RingMs,
    int? ProviderConnectMs,
    IReadOnlyList<OfferDto>? Offers = null);

public sealed record CallEventDto(long Id, Guid CallId, string? AgentId, string Type, DateTimeOffset At, JsonElement Payload);

/// <summary>An offer as the agent sees it (SSE offer.created and the reconnect snapshot).</summary>
public sealed record OfferNotice(Guid CallId, string CampaignId, string Product, string From, DateTimeOffset RingExpiresAt);

public sealed record AgentSnapshotDto(AgentDto Agent, IReadOnlyList<OfferNotice> PendingOffers);

/// <param name="TransactionRetries">Count of 40P01/40001 retries (should stay 0 with the fixed lock order).</param>
public sealed record MetricsDto(
    int Incoming,
    int Ringing,
    int Assigned,
    int Unanswered,
    int NoAgent,
    int Abandoned,
    int AgentsAvailable,
    int AgentsBusy,
    int AgentsOffline,
    double? AvgAssignmentMs,
    double? P50AssignmentMs,
    double? P95AssignmentMs,
    double? P99AssignmentMs,
    double? OffersPerCall,
    int LostClaims,
    double? AbandonmentRate,
    int StaleAgents,
    long TransactionRetries);
