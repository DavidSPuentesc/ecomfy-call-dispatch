using Dispatch.Domain;

namespace Dispatch.Application;

/// <summary>Validates the command and delegates the atomic transition to its repository.</summary>
public sealed class AckOffer(ICallRepository repository) : IUseCase<AckOfferCommand, Unit>
{
    public async Task<Result<Unit>> ExecuteAsync(AckOfferCommand command, CancellationToken ct = default)
    {
        if (command is null || !(command.CallId != Guid.Empty && UseCaseEvents.Text(command.AgentId))) return UseCaseEvents.Invalid<Unit>();
        return await repository.AckOfferAsync(command, ct);
    }
}
