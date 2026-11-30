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
        if (!value.Duplicate)
        {
            var call = await repository.GetCallAsync(value.CallId, CancellationToken.None);
            UseCaseEvents.Emit(publisher, clock, EventTypes.CallCreated, value.CallId, data: call);
            UseCaseEvents.Emit(publisher, clock, value.Status == CallStatus.RINGING ? EventTypes.CallRinging : EventTypes.CallNoAgent,
                value.CallId, data: value.Status == CallStatus.RINGING ? (object?)call : new { callId = value.CallId, at = clock.UtcNow });
            foreach (var agent in value.OfferedAgentIds)
                UseCaseEvents.Emit(publisher, clock, EventTypes.OfferCreated, value.CallId, agent,
                    new OfferNotice(value.CallId, command.CampaignId, command.Product, command.From, value.RingExpiresAt!.Value));
        }
        return result;
    }
}
