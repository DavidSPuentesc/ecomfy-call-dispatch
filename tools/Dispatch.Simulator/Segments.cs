using System.Text.Json;

namespace Dispatch.Simulator;

/// <summary>Server-side latency segments read from GET /api/calls/{id}/events; excludes bot think time.</summary>
internal static class Segments
{
    // Event type names mirror src/Dispatch.Domain/DomainEvents.cs; the tool only speaks the HTTP contract.
    public static (double? ReceivedToOffersMs, double? AcceptToAssignedMs) From(JsonElement events)
    {
        DateTimeOffset? received = null, offers = null, assigned = null;
        string? winner = null;
        var accepts = new List<(string? Agent, DateTimeOffset At)>();
        foreach (var e in events.EnumerateArray())
        {
            var at = e.GetProperty("at").GetDateTimeOffset();
            var agent = e.TryGetProperty("agentId", out var a) && a.ValueKind == JsonValueKind.String ? a.GetString() : null;
            switch (e.GetProperty("type").GetString())
            {
                case "call.received": received ??= at; break;
                case "offers.created": offers ??= at; break;
                case "accept.received": accepts.Add((agent, at)); break;
                case "call.assigned": assigned ??= at; winner ??= agent; break;
            }
        }
        // Losers also log accept.received; only the winner's accept measures the claim path.
        var accept = accepts.Where(x => x.Agent == winner).Select(x => (DateTimeOffset?)x.At).LastOrDefault();
        return (received is { } r && offers is { } o ? (o - r).TotalMilliseconds : null,
            accept is { } s && assigned is { } c ? (c - s).TotalMilliseconds : null);
    }

    public static double? Percentile(double[] sorted, double percentile) =>
        sorted.Length == 0 ? null : sorted[(int)Math.Ceiling(sorted.Length * percentile) - 1];
}
