using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Channels;
using Dispatch.Application;
using Dispatch.Domain;

namespace Dispatch.Infrastructure.Realtime;

/// <summary>One SSE frame, already serialized once for every subscriber.</summary>
/// <param name="CallId">Kept next to the frame so the stream can record t3/t7 after writing it.</param>
public sealed record SseMessage(long Id, string Event, string Data, Guid? CallId = null, string? AgentId = null)
{
    public string ToFrame() => $"id: {Id}\nevent: {Event}\ndata: {Data}\n\n";
}

/// <summary>A connected stream. AgentId null means the dashboard stream.</summary>
public sealed class SseSubscriber(string? agentId, int capacity)
{
    public string? AgentId { get; } = agentId;

    // Bounded + Wait mode: TryWrite returns false when full, which is how a slow client is detected.
    public Channel<SseMessage> Channel { get; } = System.Threading.Channels.Channel.CreateBounded<SseMessage>(
        new BoundedChannelOptions(capacity) { SingleReader = true, FullMode = BoundedChannelFullMode.Wait });
}

/// <summary>
/// In-memory fan-out of committed domain events to SSE subscribers (single node; see docs/01-architecture.md section 6).
/// Publish never blocks: a subscriber whose buffer is full is dropped and must reconnect and read the snapshot.
/// </summary>
public sealed class SseHub(int subscriberCapacity = SseHub.DefaultCapacity) : IEventPublisher
{
    public const int DefaultCapacity = 256;
    public const string Snapshot = "snapshot";
    public const string MetricsTick = "metrics.tick";

    public static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) },
    };

    // Routing table of docs/02-contracts.md (SSE section).
    private static readonly HashSet<string> DashboardEvents =
    [
        EventTypes.CallCreated, EventTypes.CallRinging, EventTypes.CallAssigned,
        EventTypes.CallUnanswered, EventTypes.CallAbandoned, EventTypes.CallNoAgent,
        EventTypes.CallCompleted, EventTypes.CallFailed, EventTypes.AgentStatusChanged, MetricsTick,
    ];

    private static readonly HashSet<string> AgentEvents =
    [
        EventTypes.OfferCreated, EventTypes.CallAssigned, EventTypes.CallTaken,
        EventTypes.CallUnanswered, EventTypes.CallAbandoned, EventTypes.CallNoAgent,
        EventTypes.CallCompleted, EventTypes.CallFailed, EventTypes.OfferCancelled, EventTypes.OfferExpired,
    ];

    private readonly ConcurrentDictionary<SseSubscriber, byte> _subscribers = new();
    private long _lastId;
    private int _dirty;

    public bool HasDashboardSubscribers => _subscribers.Keys.Any(s => s.AgentId is null);

    public SseSubscriber Subscribe(string? agentId)
    {
        var subscriber = new SseSubscriber(agentId, subscriberCapacity);
        _subscribers.TryAdd(subscriber, 0);
        return subscriber;
    }

    public void Unsubscribe(SseSubscriber subscriber)
    {
        _subscribers.TryRemove(subscriber, out _);
        subscriber.Channel.Writer.TryComplete();
    }

    /// <summary>Builds a frame with the next id (also used for the per-connection snapshot).</summary>
    public SseMessage CreateMessage(string type, object data, Guid? callId = null, string? agentId = null) =>
        new(Interlocked.Increment(ref _lastId), type, JsonSerializer.Serialize(data, JsonOptions), callId, agentId);

    /// <summary>Events with an AgentId reach that agent's stream; dashboard types reach every dashboard.</summary>
    public void Publish(DomainEvent domainEvent)
    {
        if (domainEvent.Type != MetricsTick) Interlocked.Exchange(ref _dirty, 1);

        var toDashboard = DashboardEvents.Contains(domainEvent.Type);
        var toAgent = domainEvent.AgentId is not null && AgentEvents.Contains(domainEvent.Type);
        if (!toDashboard && !toAgent) return;

        var message = CreateMessage(
            domainEvent.Type,
            domainEvent.Data ?? new { domainEvent.CallId, domainEvent.AgentId, domainEvent.At },
            domainEvent.CallId,
            domainEvent.AgentId);

        // Two concurrent Publish calls can write their frames in either order, so ids are unique but not always
        // increasing on the wire. Harmless: we do not support Last-Event-ID replay and each event overwrites state.
        foreach (var subscriber in _subscribers.Keys)
        {
            var wanted = subscriber.AgentId is null
                ? toDashboard
                : toAgent && string.Equals(subscriber.AgentId, domainEvent.AgentId, StringComparison.Ordinal);
            if (wanted && !subscriber.Channel.Writer.TryWrite(message)) Unsubscribe(subscriber);
        }
    }

    /// <summary>True once per batch of state changes since the last call (metrics.tick coalescing).</summary>
    public bool TakeDirty() => Interlocked.Exchange(ref _dirty, 0) == 1;
}
