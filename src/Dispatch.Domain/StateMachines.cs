namespace Dispatch.Domain;

/// <summary>Outcome of a transition check: expected rejections are values, not exceptions.</summary>
public readonly record struct Transition(bool IsAllowed, string? Reason)
{
    public static Transition Allowed => new(true, null);
    public static Transition Rejected(string reason) => new(false, reason);
}

/// <summary>Checks the lifecycle edges; terminal calls cannot reopen.</summary>
public static class CallStateMachine
{
    public static Transition CanTransition(CallStatus from, CallStatus to) => (from, to) switch
    {
        (CallStatus.RECEIVED, CallStatus.RINGING or CallStatus.NO_AGENT_AVAILABLE) => Transition.Allowed,
        (CallStatus.RINGING, CallStatus.ASSIGNED or CallStatus.UNANSWERED or CallStatus.ABANDONED) => Transition.Allowed,
        (CallStatus.ASSIGNED, CallStatus.COMPLETED or CallStatus.FAILED) => Transition.Allowed,
        _ => Transition.Rejected("INVALID_TRANSITION")
    };

    public static bool IsTerminal(CallStatus status) => status is
        CallStatus.COMPLETED or CallStatus.UNANSWERED or CallStatus.NO_AGENT_AVAILABLE or
        CallStatus.ABANDONED or CallStatus.FAILED;
}

/// <summary>Offers can leave PENDING once, preventing late acceptance.</summary>
public static class OfferStateMachine
{
    public static Transition CanTransition(OfferStatus from, OfferStatus to) =>
        from == OfferStatus.PENDING && to is OfferStatus.ACCEPTED or OfferStatus.REJECTED or OfferStatus.EXPIRED or OfferStatus.CANCELLED
            ? Transition.Allowed
            : Transition.Rejected("INVALID_TRANSITION");
}

/// <summary>Manual status changes cannot release an active call; the system clears ownership on completion.</summary>
public static class AgentStateMachine
{
    public static Transition CanTransition(AgentStatus from, AgentStatus to, bool holdsCall) =>
        Enum.IsDefined(from) && Enum.IsDefined(to) &&
        (!holdsCall || (from == AgentStatus.BUSY && to == AgentStatus.BUSY))
            ? Transition.Allowed
            : Transition.Rejected("INVALID_TRANSITION");
}
