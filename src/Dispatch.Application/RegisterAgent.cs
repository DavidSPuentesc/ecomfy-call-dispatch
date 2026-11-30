using Dispatch.Domain;

namespace Dispatch.Application;

/// <summary>Validates the command and delegates the atomic transition to its repository.</summary>
public sealed class RegisterAgent(IAgentRepository repository, IEventPublisher publisher, IClock clock) : IUseCase<RegisterAgentCommand, AgentDto>
{
    public async Task<Result<AgentDto>> ExecuteAsync(RegisterAgentCommand command, CancellationToken ct = default)
    {
        if (command is null || !((command.Id is null || UseCaseEvents.Text(command.Id)) && UseCaseEvents.Text(command.Name) && command.Campaigns is not null && command.Products is not null && command.Campaigns.All(UseCaseEvents.Text) && command.Products.All(UseCaseEvents.Text) && (command.Profile is null || command.Profile.Value.ValueKind == System.Text.Json.JsonValueKind.Object))) return UseCaseEvents.Invalid<AgentDto>();
        var result = await repository.RegisterAgentAsync(command, ct);
        if (!result.IsSuccess) return result;
        var value = result.Value!;
        UseCaseEvents.Status(publisher, clock, new(value.Id, value.Status, value.CurrentCallId, []));
        return result;
    }
}
