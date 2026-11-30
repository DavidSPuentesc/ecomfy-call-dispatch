using Dispatch.Domain;

namespace Dispatch.Application;

/// <summary>Validates the command and delegates the atomic transition to its repository.</summary>
public sealed class CompleteCall(ICallRepository repository, IEventPublisher publisher, IClock clock) : IUseCase<CompleteCallCommand, CallEndedResult>, IUseCase<ProviderCompletedCommand, CallEndedResult>
{
    public async Task<Result<CallEndedResult>> ExecuteAsync(CompleteCallCommand command, CancellationToken ct = default)
    {
        if (command is null || !(command.CallId != Guid.Empty && UseCaseEvents.Text(command.AgentId))) return UseCaseEvents.Invalid<CallEndedResult>();
        var result = await repository.CompleteAsync(command, ct);
        if (!result.IsSuccess) return result;
        var value = result.Value!;
        UseCaseEvents.End(publisher, clock, value);
        return result;
    }
    /// <summary>Completes a call by provider identity using the same idempotent repository transition.</summary>
    public async Task<Result<CallEndedResult>> ExecuteAsync(ProviderCompletedCommand command, CancellationToken ct = default)
    {
        if (command is null || !UseCaseEvents.Text(command.Provider) || !UseCaseEvents.Text(command.ProviderCallId))
            return UseCaseEvents.Invalid<CallEndedResult>();
        var result = await repository.CompleteByProviderAsync(command, ct);
        if (result.IsSuccess) UseCaseEvents.End(publisher, clock, result.Value!);
        return result;
    }
}
