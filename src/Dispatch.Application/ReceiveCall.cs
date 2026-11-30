using Dispatch.Domain;

namespace Dispatch.Application;

/// <summary>Validates the command and delegates the atomic transition to its repository.</summary>
public sealed class ReceiveCall(ICallRepository repository, IEventPublisher publisher, IClock clock) : IUseCase<ReceiveCallCommand, ReceiveCallResult>
{
    public async Task<Result<ReceiveCallResult>> ExecuteAsync(ReceiveCallCommand command, CancellationToken ct = default)
    {
        if (command is null || !(UseCaseEvents.Text(command.Provider) && UseCaseEvents.Text(command.ProviderCallId) && UseCaseEvents.Text(command.From) && UseCaseEvents.Text(command.CampaignId) && UseCaseEvents.Text(command.Product) && command.ProviderConnectMs is not < 0)) return UseCaseEvents.Invalid<ReceiveCallResult>();
        var result = await repository.ReceiveCallAsync(command, clock.UtcNow, ct);
        if (!result.IsSuccess) return result;
        var value = result.Value!;
        if (value.Duplicate) return result;
        // Offers first, built from command + result only: a failed dashboard read below must not leave agents unrung.
        foreach (var agent in value.OfferedAgentIds)
            UseCaseEvents.Emit(publisher, clock, EventTypes.OfferCreated, value.CallId, agent,
                new OfferNotice(value.CallId, command.CampaignId, command.Product, command.From, value.RingExpiresAt!.Value));
        var call = await repository.GetCallAsync(value.CallId, ct);
        UseCaseEvents.Emit(publisher, clock, EventTypes.CallCreated, value.CallId, data: call);
        if (value.Status == CallStatus.RINGING)
            UseCaseEvents.Emit(publisher, clock, EventTypes.CallRinging, value.CallId, data: call);
        else
        {
            var endedAt = call?.EndedAt ?? clock.UtcNow;
            UseCaseEvents.Emit(publisher, clock, EventTypes.CallNoAgent, value.CallId, data: new { callId = value.CallId, at = endedAt }, at: endedAt);
        }
        return result;
    }
}
