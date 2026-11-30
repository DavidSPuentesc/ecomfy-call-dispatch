namespace Dispatch.Domain;

/// <summary>A state change or measurement point. Persisted in call_events and fanned out over SSE.</summary>
/// <param name="Data">JSON-serializable payload (the SSE "data" of docs/02-contracts.md).</param>
public sealed record DomainEvent(string Type, Guid? CallId, string? AgentId, DateTimeOffset At, object? Data = null);

/// <summary>The one place where call_events.type and SSE event names are spelled.</summary>
public static class EventTypes
{
    // measurement points t0..t7 (docs/01-architecture.md section 7)
    public const string CallReceived = "call.received";
    public const string CallPersisted = "call.persisted";
    public const string OffersCreated = "offers.created";
    public const string OfferSent = "offer.sent";
    public const string OfferDelivered = "offer.delivered";
    public const string AcceptReceived = "accept.received";
    public const string ClaimCommitted = "claim.committed";
    public const string AssignedEmitted = "assigned.emitted";

    // state changes
    public const string CallCreated = "call.created";
    public const string CallRinging = "call.ringing";
    public const string OfferCreated = "offer.created";
    public const string CallAssigned = "call.assigned";
    public const string CallTaken = "call.taken";
    public const string CallUnanswered = "call.unanswered";
    public const string CallAbandoned = "call.abandoned";
    public const string CallNoAgent = "call.no_agent";
    public const string CallCompleted = "call.completed";
    public const string CallFailed = "call.failed";
    public const string OfferRejected = "offer.rejected";
    public const string OfferCancelled = "offer.cancelled";
    public const string OfferExpired = "offer.expired";
    public const string AgentStatusChanged = "agent.status_changed";

    // not a state change: an accept that lost the race (lostClaims metric)
    public const string ClaimLost = "claim.lost";
}
