using Dispatch.Domain;

namespace Dispatch.Application;

/// <summary>Validates the command and delegates the atomic transition to its repository.</summary>
public sealed class HangupCall(ICallRepository repository, IEventPublisher publisher, IClock clock) : IUseCase<HangupCommand, CallEndedResult>
{
    public async Task<Result<CallEndedResult>> ExecuteAsync(HangupCommand command, CancellationToken ct = default)
    {
        if (command is null || !(UseCaseEvents.Text(command.Provider) && UseCaseEvents.Text(command.ProviderCallId))) return UseCaseEvents.Invalid<CallEndedResult>();
        var result = await repository.HangupAsync(command, ct);
        if (!result.IsSuccess) return result;
        var value = result.Value!;
        UseCaseEvents.End(publisher, clock, value);
        return result;
    }
}
