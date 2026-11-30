using Dispatch.Domain;

namespace Dispatch.Application;

/// <summary>Validates the command and delegates the atomic transition to its repository.</summary>
public sealed class RecordHeartbeat(IAgentRepository repository) : IUseCase<HeartbeatCommand, Unit>
{
    public async Task<Result<Unit>> ExecuteAsync(HeartbeatCommand command, CancellationToken ct = default)
    {
        if (command is null || !(UseCaseEvents.Text(command.AgentId))) return UseCaseEvents.Invalid<Unit>();
        var result = await repository.HeartbeatAsync(command, ct);
        if (!result.IsSuccess) return result;
        
        return result;
    }
}
