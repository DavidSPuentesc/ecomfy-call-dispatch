using Dispatch.Application;
using Dispatch.Domain;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Dispatch.Integration.Tests.Api;

/// <summary>Stream framing and startup guards over fakes. The real three-agent race is in PgApiTests.</summary>
public sealed class SseStreamTests
{
    private static readonly Guid CallId = Guid.Parse("44444444-4444-4444-4444-444444444444");

    // Safety net only: a broken stream fails the test instead of hanging it. Nothing waits on time.
    private static CancellationToken Timeout() => new CancellationTokenSource(TimeSpan.FromSeconds(30)).Token;

    private static async Task<(HttpResponseMessage Response, SseReader Reader)> OpenAsync(HttpClient client, string url, CancellationToken ct)
    {
        var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        return (response, new SseReader(await response.Content.ReadAsStreamAsync(ct)));
    }

    [Fact]
    public async Task dashboard_stream_sends_snapshot_first_then_live_events()
    {
        using var f = new ApiFactory();
        f.Calls.CallList.Add(TestData.Call(CallId));
        f.Agents.AgentList.Add(TestData.Agent("AGT-1"));
        var ct = Timeout();

        var (response, sse) = await OpenAsync(f.CreateClient(), "/api/stream/dashboard", ct);
        using var _ = response;

        Assert.Equal("text/event-stream", response.Content.Headers.ContentType?.MediaType);
        var snapshot = await sse.NextAsync(ct);
        Assert.Equal("snapshot", snapshot.Event);
        Assert.Equal(CallId, snapshot.Data.GetProperty("calls")[0].GetProperty("id").GetGuid());
        Assert.Equal("AGT-1", snapshot.Data.GetProperty("agents")[0].GetProperty("id").GetString());
        Assert.Equal(0, snapshot.Data.GetProperty("metrics").GetProperty("incoming").GetInt32());

        f.Hub.Publish(new DomainEvent(EventTypes.CallRinging, CallId, null, f.Clock.UtcNow, TestData.Call(CallId)));
        var ringing = await sse.NextAsync(ct);
        Assert.Equal("call.ringing", ringing.Event);
        Assert.Equal("RINGING", ringing.Data.GetProperty("status").GetString());
    }

    [Fact]
    public void demo_claim_delay_cannot_be_enabled_in_production()
    {
        using var f = new ApiFactory().WithWebHostBuilder(b => b
            .UseEnvironment("Production")
            .UseSetting("Dispatch:Demo:ArtificialClaimDelayMs", "250"));

        var error = Assert.Throws<InvalidOperationException>(() => f.CreateClient());
        Assert.Contains("ArtificialClaimDelayMs", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void production_starts_when_demo_delay_is_zero()
    {
        using var f = new ApiFactory().WithWebHostBuilder(b => b.UseEnvironment("Production"));

        using var client = f.CreateClient();
    }
}
