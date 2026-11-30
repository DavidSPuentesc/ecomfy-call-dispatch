using Dispatch.Domain;

namespace Dispatch.Application;

/// <summary>Runs presence and assignment sweeps, publishing each batch after its commit.</summary>
public sealed class ReapStaleAgents(IAgentRepository repository, IEventPublisher publisher, IClock clock)
    : IUseCase<ReapStaleAgentsCommand, ReapResult>
{
    public async Task<Result<ReapResult>> ExecuteAsync(ReapStaleAgentsCommand command, CancellationToken ct = default)
    {
        if (command is null) return UseCaseEvents.Invalid<ReapResult>();
        var offline = await repository.MarkStaleAgentsOfflineAsync(ct);
        foreach (var change in offline) UseCaseEvents.Status(publisher, clock, change);
        var reaped = await repository.ReapStaleAssignedAsync(ct);
        foreach (var call in reaped)
            UseCaseEvents.End(publisher, clock, new(call.CallId, CallStatus.FAILED, true, call.AgentId, [], call.At));
        return Result<ReapResult>.Ok(new(offline, reaped));
    }
}
