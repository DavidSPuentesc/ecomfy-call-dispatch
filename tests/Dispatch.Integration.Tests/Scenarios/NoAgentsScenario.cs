using System.Net;
using Dispatch.Domain;
using Dispatch.Integration.Tests.Api;
using Dispatch.Integration.Tests.Persistence;

namespace Dispatch.Integration.Tests.Scenarios;

/// <summary>Scenario 6: nobody can take the call, so it ends at once as NO_AGENT_AVAILABLE (no wait queue in the MVP).</summary>
[Collection(PgCollection.Name)]
public sealed class NoAgentsScenario(PgFixture fixture)
{
    [Fact]
    public async Task no_eligible_agents_ends_as_NO_AGENT_AVAILABLE_with_event()
    {
        using var host = new ScenarioHost(fixture);
        var w = host.World;
        var campaign = await w.CampaignAsync();
        var other = await w.CampaignAsync();
        // near misses, one per eligibility rule: offline, wrong product, wrong campaign
        World.Ok(await w.Agents.RegisterAgentAsync(new(ScenarioHost.NewId("AGT"), "offline", [campaign], [World.Product], null), default));
        var wrongProduct = World.Ok(await w.Agents.RegisterAgentAsync(new(ScenarioHost.NewId("AGT"), "auto only", [campaign], ["AUTO"], null), default)).Id;
        World.Ok(await w.Agents.SetStatusAsync(new(wrongProduct, AgentStatus.AVAILABLE), default));
        await w.AvailableAgentsAsync(other, 1);
        var noAgentBefore = (await host.MetricsAsync()).GetProperty("noAgent").GetInt32();

        using var response = await host.IncomingAsync(campaign, ScenarioHost.NewId("SIM"));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await response.JsonAsync();
        Assert.Equal("NO_AGENT_AVAILABLE", body.GetProperty("status").GetString());
        var callId = body.GetProperty("callId").GetGuid();
        var call = await host.GetAsync($"/api/calls/{callId}");
        Assert.Equal("NO_AGENT_AVAILABLE", call.GetProperty("status").GetString());
        Assert.Equal("no_agent", call.GetProperty("endReason").GetString());
        Assert.Equal(0, call.GetProperty("offers").GetArrayLength());
        var events = await host.GetAsync($"/api/calls/{callId}/events");
        Assert.Contains(events.EnumerateArray(), e => e.GetProperty("type").GetString() == EventTypes.CallNoAgent);
        Assert.Equal(noAgentBefore + 1, (await host.MetricsAsync()).GetProperty("noAgent").GetInt32());
        await host.AssertInvariantsAsync(campaign);
    }
}
