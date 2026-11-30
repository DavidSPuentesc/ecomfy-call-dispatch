using Dispatch.Domain;

namespace Dispatch.Application;

/// <summary>Validates the command and delegates the atomic transition to its repository.</summary>
public sealed class CreateCampaign(IAgentRepository repository) : IUseCase<CreateCampaignCommand, CampaignDto>
{
    public async Task<Result<CampaignDto>> ExecuteAsync(CreateCampaignCommand command, CancellationToken ct = default)
    {
        if (command is null || !(UseCaseEvents.Text(command.Id) && UseCaseEvents.Text(command.Name))) return UseCaseEvents.Invalid<CampaignDto>();
        var result = await repository.CreateCampaignAsync(command, ct);
        if (!result.IsSuccess) return result;
        
        return result;
    }
}
