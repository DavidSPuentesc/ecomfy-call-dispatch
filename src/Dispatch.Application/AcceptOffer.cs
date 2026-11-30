using Dispatch.Domain;

namespace Dispatch.Application;

/// <summary>Validates the command and delegates the atomic transition to its repository.</summary>
public sealed class AcceptOffer(ICallRepository repository, IEventPublisher publisher, IClock clock) : IUseCase<AcceptOfferCommand, AcceptOfferResult>
{
    public async Task<Result<AcceptOfferResult>> ExecuteAsync(AcceptOfferCommand command, CancellationToken ct = default)
    {
        if (command is null || !(command.CallId != Guid.Empty && UseCaseEvents.Text(command.AgentId))) return UseCaseEvents.Invalid<AcceptOfferResult>();
        var result = await repository.AcceptOfferAsync(command, clock.UtcNow, ct);
        if (!result.IsSuccess) return result;
        var value = result.Value!;
        // t6 (docs/01-architecture.md section 7): measured after the commit, so it is a separate write like t3/t7
        await repository.AppendEventsAsync([new DomainEvent(EventTypes.ClaimCommitted, value.CallId, value.AgentId, clock.UtcNow)], ct);
        UseCaseEvents.Emit(publisher, clock, EventTypes.CallAssigned, value.CallId, value.AgentId, data: new { callId = value.CallId, agentId = value.AgentId, assignedAt = value.AssignedAt }, at: value.AssignedAt);
        UseCaseEvents.Status(publisher, clock, new(value.AgentId, AgentStatus.BUSY, value.CallId, []));
        foreach (var agent in value.LoserAgentIds)
        {
            UseCaseEvents.Emit(publisher, clock, EventTypes.CallTaken, value.CallId, agent, new { callId = value.CallId, winnerAgentId = value.AgentId }, value.AssignedAt);
            UseCaseEvents.Emit(publisher, clock, EventTypes.OfferCancelled, value.CallId, agent, new { callId = value.CallId }, value.AssignedAt);
        }
        foreach (var id in value.OtherCancelledCallIds)
            UseCaseEvents.Emit(publisher, clock, EventTypes.OfferCancelled, id, value.AgentId, new { callId = id }, value.AssignedAt);
        return result;
    }
}
