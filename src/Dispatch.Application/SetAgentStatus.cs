using Dispatch.Domain;

namespace Dispatch.Application;

/// <summary>Validates the command and delegates the atomic transition to its repository.</summary>
public sealed class SetAgentStatus(IAgentRepository repository, IEventPublisher publisher, IClock clock) : IUseCase<SetAgentStatusCommand, AgentStatusChanged>
{
    public async Task<Result<AgentStatusChanged>> ExecuteAsync(SetAgentStatusCommand command, CancellationToken ct = default)
    {
        if (command is null || !(UseCaseEvents.Text(command.AgentId) && Enum.IsDefined(command.Status))) return UseCaseEvents.Invalid<AgentStatusChanged>();
        var result = await repository.SetStatusAsync(command, ct);
        if (!result.IsSuccess) return result;
        var value = result.Value!;
        UseCaseEvents.Status(publisher, clock, value);
        return result;
    }
}
