namespace Dispatch.Domain;

// Member names are spelled exactly like the database CHECK values and the JSON contract,
// so the same string travels DB -> Dapper -> C# -> JSON with no mapping layer.
#pragma warning disable CA1707 // underscores are intentional (NO_AGENT_AVAILABLE)

public enum CallStatus { RECEIVED, RINGING, ASSIGNED, COMPLETED, UNANSWERED, NO_AGENT_AVAILABLE, ABANDONED, FAILED }

public enum AgentStatus { OFFLINE, AVAILABLE, BUSY }

public enum OfferStatus { PENDING, ACCEPTED, REJECTED, EXPIRED, CANCELLED }

#pragma warning restore CA1707
