using System.Net;
using Dispatch.Integration.Tests.Api;
using Dispatch.Integration.Tests.Persistence;

namespace Dispatch.Integration.Tests.Scenarios;

/// <summary>Scenario 5: the provider retries the same call.incoming; UNIQUE(provider, provider_call_id) keeps it to one call.</summary>
[Collection(PgCollection.Name)]
public sealed class DuplicateWebhookScenario(PgFixture fixture)
{
    [Fact]
    public async Task duplicate_webhook_sequential_creates_one_call()
    {
        using var host = new ScenarioHost(fixture);
        var campaign = await host.World.CampaignAsync();
        await host.World.AvailableAgentsAsync(campaign, 2);
        var providerCallId = ScenarioHost.NewId("SIM");

        using var first = await host.IncomingAsync(campaign, providerCallId);
        using var again = await host.IncomingAsync(campaign, providerCallId);

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        var (firstBody, againBody) = (await first.JsonAsync(), await again.JsonAsync());
        Assert.False(firstBody.GetProperty("duplicate").GetBoolean());
        Assert.True(againBody.GetProperty("duplicate").GetBoolean());
        var callId = firstBody.GetProperty("callId").GetGuid();
        Assert.Equal(callId, againBody.GetProperty("callId").GetGuid());
        await AssertOneCallWithOneOfferSetAsync(host, campaign, providerCallId, callId, offers: 2);
    }

    [Fact]
    public async Task duplicate_webhook_concurrent_x10_creates_one_call()
    {
        using var host = new ScenarioHost(fixture);
        var campaign = await host.World.CampaignAsync();
        await host.World.AvailableAgentsAsync(campaign, 3);
        var providerCallId = ScenarioHost.NewId("SIM");

        var responses = await Persistence.Concurrency.RaceAsync(Enumerable.Range(0, 10)
            .Select(_ => (Func<Task<HttpResponseMessage>>)(() => host.IncomingAsync(campaign, providerCallId))).ToList());
        var bodies = await Task.WhenAll(responses.Select(r => r.JsonAsync()));

        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Created);
        Assert.Equal(9, responses.Count(r => r.StatusCode == HttpStatusCode.OK));
        Assert.Equal(9, bodies.Count(b => b.GetProperty("duplicate").GetBoolean()));
        var callId = Assert.Single(bodies.Select(b => b.GetProperty("callId").GetGuid()).Distinct());
        await AssertOneCallWithOneOfferSetAsync(host, campaign, providerCallId, callId, offers: 3);
        foreach (var r in responses) r.Dispose();
    }

    private static async Task AssertOneCallWithOneOfferSetAsync(ScenarioHost host, string campaign, string providerCallId, Guid callId, int offers)
    {
        var w = host.World;
        Assert.Equal(1L, await w.ScalarAsync<long>("select count(*) from calls where provider_call_id = @providerCallId", new { providerCallId }));
        Assert.Equal((long)offers, await w.ScalarAsync<long>("select count(*) from call_offers where call_id = @callId", new { callId }));
        Assert.Equal(1L, await w.ScalarAsync<long>("select count(*) from call_events where call_id = @callId and type = 'offers.created'", new { callId }));
        await host.AssertInvariantsAsync(campaign);
    }
}
