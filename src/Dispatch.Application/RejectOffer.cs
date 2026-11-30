using Dispatch.Domain;

namespace Dispatch.Application;

/// <summary>Validates the command and delegates the atomic transition to its repository.</summary>
public sealed class RejectOffer(ICallRepository repository, IEventPublisher publisher, IClock clock) : IUseCase<RejectOfferCommand, RejectOfferResult>
{
    public async Task<Result<RejectOfferResult>> ExecuteAsync(RejectOfferCommand command, CancellationToken ct = default)
    {
        if (command is null || !(command.CallId != Guid.Empty && UseCaseEvents.Text(command.AgentId))) return UseCaseEvents.Invalid<RejectOfferResult>();
        var result = await repository.RejectOfferAsync(command, ct);
        if (!result.IsSuccess) return result;
        var value = result.Value!;
        UseCaseEvents.Emit(publisher, clock, EventTypes.OfferRejected, value.CallId, value.AgentId, new { callId = value.CallId }, value.At);
        return result;
    }
}
