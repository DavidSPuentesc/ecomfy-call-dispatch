using Dispatch.Domain;

namespace Dispatch.Application;

/// <summary>Expires ringing calls and publishes only committed transitions.</summary>
public sealed class ExpireRinging(ICallRepository repository, IEventPublisher publisher, IClock clock)
    : IUseCase<ExpireRingingCommand, IReadOnlyList<ExpiredCall>>
{
    public async Task<Result<IReadOnlyList<ExpiredCall>>> ExecuteAsync(ExpireRingingCommand command, CancellationToken ct = default)
    {
        if (command is null) return UseCaseEvents.Invalid<IReadOnlyList<ExpiredCall>>();
        var expired = await repository.ExpireRingingAsync(ct);
        foreach (var call in expired)
        {
            UseCaseEvents.Emit(publisher, clock, EventTypes.CallUnanswered, call.CallId, data: new { callId = call.CallId, at = call.At }, at: call.At);
            foreach (var agent in call.ExpiredOfferAgentIds)
                UseCaseEvents.Emit(publisher, clock, EventTypes.OfferExpired, call.CallId, agent, new { callId = call.CallId }, call.At);
        }
        return Result<IReadOnlyList<ExpiredCall>>.Ok(expired);
    }
}
