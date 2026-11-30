using Dispatch.Application;
using Dispatch.Domain;
using Dispatch.Tests.Support;

namespace Dispatch.Application.Tests;

public sealed class UseCaseTests
{
    [Fact]
    public async Task invalid_input_never_reaches_repository()
    {
        var useCase = new ReceiveCall(null!, new RecordingEventPublisher(), new FakeClock());
        var result = await useCase.ExecuteAsync(new("", "id", "from", "campaign", "product", null, null), default);
        Assert.Equal(ErrorCodes.ValidationError, result.Error?.Code);
    }

    [Fact]
    public async Task invalid_agent_status_is_rejected()
    {
        var useCase = new SetAgentStatus(null!, new RecordingEventPublisher(), new FakeClock());
        var result = await useCase.ExecuteAsync(new("agent", (AgentStatus)99), default);
        Assert.Equal(ErrorCodes.ValidationError, result.Error?.Code);
    }
}
