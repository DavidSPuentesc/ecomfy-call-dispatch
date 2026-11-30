using Dispatch.Application;
using Dispatch.Domain;
using Dispatch.Infrastructure.Realtime;
using Microsoft.AspNetCore.Mvc;

namespace Dispatch.Api;

/// <summary>SSE streams: snapshot first, then live events from the SseHub, ": ping" when idle.</summary>
public static class StreamEndpoints
{
    public static readonly TimeSpan PingInterval = TimeSpan.FromSeconds(15);

    public static void MapStreams(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/stream/dashboard", (HttpContext http, [FromServices] ICallRepository calls,
                [FromServices] IAgentRepository agents, CancellationToken ct) =>
            StreamAsync(http, agentId: null, async () => new
            {
                metrics = await calls.GetMetricsAsync(ct),
                calls = await calls.ListCallsAsync(new CallQuery(null, null), ct),
                agents = await agents.ListAgentsAsync(ct),
            }, ct));

        app.MapGet("/api/stream/agents/{agentId}", (string agentId, HttpContext http,
                [FromServices] IAgentRepository agents, CancellationToken ct) =>
            StreamAsync(http, agentId, async () => await agents.GetSnapshotAsync(agentId, ct), ct));
    }

    private static async Task<IResult> StreamAsync(HttpContext http, string? agentId, Func<Task<object?>> loadSnapshot, CancellationToken ct)
    {
        var services = http.RequestServices;
        var hub = services.GetRequiredService<SseHub>();

        // Subscribe BEFORE reading the snapshot: an event committed in between arrives twice, never zero times.
        var subscriber = hub.Subscribe(agentId);
        try
        {
            var snapshot = await loadSnapshot();
            if (snapshot is null) return ApiResults.Error(ErrorCodes.NotFound, $"Agent '{agentId}' does not exist.");

            http.Response.ContentType = "text/event-stream";
            http.Response.Headers.CacheControl = "no-cache";
            await http.Response.WriteAsync(hub.CreateMessage(SseHub.Snapshot, snapshot).ToFrame(), ct);
            await http.Response.Body.FlushAsync(ct);

            var reader = subscriber.Channel.Reader;
            while (true)
            {
                using var idle = CancellationTokenSource.CreateLinkedTokenSource(ct);
                idle.CancelAfter(PingInterval);
                bool open;
                try { open = await reader.WaitToReadAsync(idle.Token); }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                {
                    await http.Response.WriteAsync(": ping\n\n", ct);
                    await http.Response.Body.FlushAsync(ct);
                    continue;
                }
                if (!open) break; // dropped as a slow subscriber: the client reconnects and gets a fresh snapshot

                var written = new List<SseMessage>();
                while (reader.TryRead(out var message))
                {
                    await http.Response.WriteAsync(message.ToFrame(), ct);
                    written.Add(message);
                }
                await http.Response.Body.FlushAsync(ct);
                if (agentId is not null) await RecordDeliveryAsync(services, agentId, written, ct);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // client disconnected
        }
        finally
        {
            hub.Unsubscribe(subscriber);
        }
        return Results.Empty;
    }

    // t3 offer.sent and t7 assigned.emitted: taken when the frame is actually written to the agent's stream.
    private static async Task RecordDeliveryAsync(IServiceProvider services, string agentId, List<SseMessage> written, CancellationToken ct)
    {
        var clock = services.GetRequiredService<IClock>();
        var marks = written
            .Where(m => m.AgentId == agentId && m.Event is EventTypes.OfferCreated or EventTypes.CallAssigned)
            .Select(m => new DomainEvent(
                m.Event == EventTypes.OfferCreated ? EventTypes.OfferSent : EventTypes.AssignedEmitted, m.CallId, agentId, clock.UtcNow))
            .ToList();
        if (marks.Count == 0) return;

        try { await services.GetRequiredService<ICallRepository>().AppendEventsAsync(marks, ct); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // A lost measurement must not kill the agent's stream.
            services.GetRequiredService<ILoggerFactory>().CreateLogger("Dispatch.Streams").LogWarning(ex, "Could not record delivery marks");
        }
    }
}
