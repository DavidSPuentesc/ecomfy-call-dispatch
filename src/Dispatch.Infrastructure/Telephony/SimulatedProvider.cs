using System.Collections.Concurrent;
using Dispatch.Application;

namespace Dispatch.Infrastructure.Telephony;

/// <summary>Fake outbound telephony: records every action; ConnectAsync waits the configured simulated connect time.</summary>
public sealed class SimulatedProvider(TimeSpan connectTime) : ITelephonyProvider
{
    // shortcut: unbounded in-memory log, fine for demos and the 500-call load; cap it if the API runs for days.
    private readonly ConcurrentQueue<string> _actions = new();

    public IReadOnlyCollection<string> Actions => _actions;

    public Task RingAgentAsync(string providerCallId, string agentId, CancellationToken ct)
    {
        _actions.Enqueue($"ring {providerCallId} {agentId}");
        return Task.CompletedTask;
    }

    public async Task ConnectAsync(string providerCallId, string agentId, CancellationToken ct)
    {
        if (connectTime > TimeSpan.Zero) await Task.Delay(connectTime, ct);
        _actions.Enqueue($"connect {providerCallId} {agentId}");
    }

    public Task HangupAsync(string providerCallId, CancellationToken ct)
    {
        _actions.Enqueue($"hangup {providerCallId}");
        return Task.CompletedTask;
    }
}
