using Dispatch.Domain;
using Dispatch.Infrastructure.Realtime;
using Dispatch.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Dispatch.Integration.Tests.Api;

public sealed class SseHubTests
{
    private static readonly Guid CallId = Guid.Parse("33333333-3333-3333-3333-333333333333");
    private static readonly DateTimeOffset T = new(2026, 11, 28, 22, 0, 0, TimeSpan.Zero);

    private static List<string> Drain(SseSubscriber s)
    {
        var events = new List<string>();
        while (s.Channel.Reader.TryRead(out var m)) events.Add(m.Event);
        return events;
    }

    [Fact]
    public void events_are_routed_by_stream_and_agent()
    {
        var hub = new SseHub();
        var dashboard = hub.Subscribe(null);
        var a1 = hub.Subscribe("AGT-1");
        var a2 = hub.Subscribe("AGT-2");

        hub.Publish(new DomainEvent(EventTypes.CallCreated, CallId, null, T));
        hub.Publish(new DomainEvent(EventTypes.OfferCreated, CallId, "AGT-1", T));
        hub.Publish(new DomainEvent(EventTypes.CallAssigned, CallId, "AGT-1", T));
        hub.Publish(new DomainEvent(EventTypes.CallTaken, CallId, "AGT-2", T));
        hub.Publish(new DomainEvent(EventTypes.OfferSent, CallId, "AGT-1", T)); // measurement only, never streamed

        Assert.Equal([EventTypes.CallCreated, EventTypes.CallAssigned], Drain(dashboard));
        Assert.Equal([EventTypes.OfferCreated, EventTypes.CallAssigned], Drain(a1));
        Assert.Equal([EventTypes.CallTaken], Drain(a2));
    }

    [Fact]
    public void frames_have_increasing_ids_and_camelCase_data()
    {
        var hub = new SseHub();
        var agent = hub.Subscribe("AGT-1");

        hub.Publish(new DomainEvent(EventTypes.CallTaken, CallId, "AGT-1", T, new { CallId, WinnerAgentId = "AGT-2" }));
        hub.Publish(new DomainEvent(EventTypes.OfferCancelled, CallId, "AGT-1", T));

        Assert.True(agent.Channel.Reader.TryRead(out var first));
        Assert.True(agent.Channel.Reader.TryRead(out var second));
        Assert.True(second.Id > first.Id);
        Assert.Equal($$"""{"callId":"{{CallId}}","winnerAgentId":"AGT-2"}""", first.Data);
        Assert.Contains("\"agentId\":\"AGT-1\"", second.Data, StringComparison.Ordinal); // fallback payload when Data is null
        Assert.Equal($"id: {first.Id}\nevent: call.taken\ndata: {first.Data}\n\n", first.ToFrame());
    }

    [Fact]
    public void slow_subscriber_is_dropped_without_blocking_others()
    {
        var hub = new SseHub(subscriberCapacity: 2);
        var slow = hub.Subscribe(null);
        var fast = hub.Subscribe(null);

        for (var i = 0; i < 3; i++)
        {
            hub.Publish(new DomainEvent(EventTypes.CallCreated, CallId, null, T));
            Drain(fast);
        }

        Assert.Equal(2, Drain(slow).Count); // the two buffered frames are still readable, then the stream ends
        Assert.True(slow.Channel.Reader.Completion.IsCompleted);
        hub.Publish(new DomainEvent(EventTypes.CallCreated, CallId, null, T));
        Assert.Single(Drain(fast));
    }

    [Fact]
    public async Task metrics_tick_is_coalesced_and_only_sent_when_watched()
    {
        var hub = new SseHub();
        var calls = new FakeCallRepository();
        var services = new ServiceCollection().AddSingleton<Dispatch.Application.ICallRepository>(calls).BuildServiceProvider();
        var ticker = new MetricsTicker(hub, services.GetRequiredService<IServiceScopeFactory>(), new FakeClock(), NullLogger<MetricsTicker>.Instance);

        hub.Publish(new DomainEvent(EventTypes.CallCreated, CallId, null, T));
        Assert.False(await ticker.TickAsync(CancellationToken.None)); // nobody watching: change is kept

        var dashboard = hub.Subscribe(null);
        hub.Publish(new DomainEvent(EventTypes.CallRinging, CallId, null, T));
        hub.Publish(new DomainEvent(EventTypes.CallAssigned, CallId, "AGT-1", T));

        Assert.True(await ticker.TickAsync(CancellationToken.None));
        Assert.False(await ticker.TickAsync(CancellationToken.None)); // nothing changed since
        Assert.Equal([EventTypes.CallRinging, EventTypes.CallAssigned, SseHub.MetricsTick], Drain(dashboard));
    }
}
