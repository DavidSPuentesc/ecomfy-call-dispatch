namespace Dispatch.Domain;

/// <summary>Outcome of a transition check: expected rejections are values, not exceptions.</summary>
public readonly record struct Transition(bool IsAllowed, string? Reason)
{
    public static Transition Allowed => new(true, null);
    public static Transition Rejected(string reason) => new(false, reason);
}

/// <summary>Valid call transitions (docs/01-architecture.md section 3). Implemented in WP1.</summary>
public static class CallStateMachine
{
    public static Transition CanTransition(CallStatus from, CallStatus to) => throw new NotImplementedException();

    public static bool IsTerminal(CallStatus status) => throw new NotImplementedException();
}

/// <summary>Valid offer transitions: PENDING -> ACCEPTED | REJECTED | EXPIRED | CANCELLED. Implemented in WP1.</summary>
public static class OfferStateMachine
{
    public static Transition CanTransition(OfferStatus from, OfferStatus to) => throw new NotImplementedException();
}

/// <summary>Valid agent transitions. holdsCall = the agent has current_call_id set (only the system may change it). Implemented in WP1.</summary>
public static class AgentStateMachine
{
    public static Transition CanTransition(AgentStatus from, AgentStatus to, bool holdsCall) => throw new NotImplementedException();
}
