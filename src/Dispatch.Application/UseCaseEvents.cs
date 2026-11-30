using Dispatch.Domain;

namespace Dispatch.Application;

// Events are constructed only from committed repository results.
internal static class UseCaseEvents
{
    internal static bool Text(string? value) => !string.IsNullOrWhiteSpace(value);
    internal static Result<T> Invalid<T>() => Result<T>.Fail(ErrorCodes.ValidationError, "Invalid command.");
    internal static void Emit(IEventPublisher publisher, IClock clock, string type, Guid? callId = null, string? agentId = null, object? data = null, DateTimeOffset? at = null)
        => publisher.Publish(new(type, callId, agentId, at ?? clock.UtcNow, data));

    internal static void Status(IEventPublisher publisher, IClock clock, AgentStatusChanged change)
    {
        Emit(publisher, clock, EventTypes.AgentStatusChanged, agentId: change.AgentId,
            data: new { agentId = change.AgentId, status = change.Status, currentCallId = change.CurrentCallId });
        foreach (var id in change.ExpiredOfferCallIds)
            Emit(publisher, clock, EventTypes.OfferExpired, id, change.AgentId, new { callId = id });
        foreach (var offer in change.LateOffers ?? [])
            Emit(publisher, clock, EventTypes.OfferCreated, offer.CallId, change.AgentId, offer);
    }

    internal static void End(IEventPublisher publisher, IClock clock, CallEndedResult ended)
    {
        if (!ended.Changed) return;
        var type = ended.Status switch
        {
            CallStatus.ABANDONED => EventTypes.CallAbandoned,
            CallStatus.FAILED => EventTypes.CallFailed,
            _ => EventTypes.CallCompleted
        };
        Emit(publisher, clock, type, ended.CallId, data: new { callId = ended.CallId, at = ended.EndedAt }, at: ended.EndedAt);
        foreach (var agent in ended.CancelledOfferAgentIds)
            Emit(publisher, clock, EventTypes.OfferCancelled, ended.CallId, agent, new { callId = ended.CallId }, ended.EndedAt);
        if (ended.AgentId is { } agentId)
            Status(publisher, clock, new(agentId, ended.Status == CallStatus.FAILED ? AgentStatus.OFFLINE : AgentStatus.AVAILABLE, null, [], ended.LateOffers));
    }
}
