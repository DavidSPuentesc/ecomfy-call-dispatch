using System.Collections.Concurrent;
using System.Text.Json;

namespace Dispatch.Simulator;

internal sealed class Bot(Api api, string id, string profile, int seed, double disconnectRate, int jitter, bool complete)
{
    private readonly ConcurrentDictionary<string, byte> seen = new();
    private readonly List<Task> actions = [];
    public TaskCompletionSource Ready { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public int Errors;
    public int Reconnects;

    public async Task Run(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                using var connection = CancellationTokenSource.CreateLinkedTokenSource(ct);
                var heartbeat = Heartbeat(connection.Token);
                try
                {
                    var snapshot = await api.Get($"api/agents/{id}/snapshot", ct);
                    Recover(snapshot, connection);
                    await api.Stream(id, (type, data) =>
                    {
                        if (type == "offer.created") Offer(data, connection);
                        if (type == "snapshot") Recover(data, connection);
                        return Task.CompletedTask;
                    }, Ready, connection.Token);
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
                // the hub drops a subscriber whose buffer is full (by design); reconnect + snapshot recovers the offers
                catch (IOException) { Interlocked.Increment(ref Reconnects); }
                catch (HttpRequestException ex) { Interlocked.Increment(ref Errors); Console.Error.WriteLine($"{id} stream: {ex.Message}"); }
                finally
                {
                    connection.Cancel();
                    try { await heartbeat; } catch (OperationCanceledException) { }
                    await Task.WhenAll(actions);
                    actions.Clear();
                }
                await Task.Delay(1000, ct);
                // Heartbeats do not restore availability after a disconnected agent expires.
                var state = await api.Get($"api/agents/{id}/snapshot", ct);
                if (state.GetProperty("agent").GetProperty("status").GetString() == "OFFLINE")
                    Api.Require(await api.Send($"api/agents/{id}/status", new { status = "AVAILABLE" }, ct, HttpMethod.Patch));
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { Ready.TrySetCanceled(ct); }
        catch (Exception ex) { Ready.TrySetException(ex); throw; }
    }
    private void Recover(JsonElement data, CancellationTokenSource connection)
    {
        if (data.TryGetProperty("pendingOffers", out var offers))
            foreach (var offer in offers.EnumerateArray()) Offer(offer, connection);
    }
    private void Offer(JsonElement offer, CancellationTokenSource connection)
    {
        var callId = offer.GetProperty("callId").GetString()!;
        if (!seen.TryAdd(callId, 0)) return;
        var decision = new Decisions(DecisionSeed(seed, id, callId)).Next(profile, disconnectRate, jitter);
        actions.Add(Act(callId, decision, connection));
    }
    // Stable FNV-style hash: decisions do not depend on concurrent SSE delivery order or process hash randomization.
    internal static int DecisionSeed(int seed, string agentId, string callId)
    {
        var hash = unchecked((uint)seed);
        foreach (var ch in agentId + callId) hash = unchecked((hash ^ ch) * 16777619);
        return unchecked((int)hash);
    }
    private async Task Act(string callId, Decision decision, CancellationTokenSource connection)
    {
        var ct = connection.Token;
        try
        {
            if (decision.Action == "skip") return;
            var ack = await api.Send($"api/calls/{callId}/ack", new { agentId = id }, ct);
            if ((int)ack.Status == 409) return; // the offer was already taken, cancelled or expired: a normal loss
            Api.Require(ack);
            await Task.Delay(decision.DelayMs, ct);
            if (decision.Action == "disconnect") { connection.Cancel(); return; }
            var result = await api.Send($"api/calls/{callId}/{decision.Action}", new { agentId = id }, ct);
            if ((int)result.Status == 409) return;
            Api.Require(result);
            if (complete && decision.Action == "accept")
                Api.Require(await api.Send($"api/calls/{callId}/complete", new { agentId = id }, ct));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (HttpRequestException ex) { Interlocked.Increment(ref Errors); Console.Error.WriteLine($"{id} {decision.Action} {callId}: {ex.Message}"); }
    }
    private async Task Heartbeat(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5));
        do
        {
            // A failed heartbeat is counted, not thrown: it would escape the reconnect finally and abort the whole run.
            try { Api.Require(await api.Send($"api/agents/{id}/heartbeat", new { }, ct)); }
            catch (HttpRequestException ex) { Interlocked.Increment(ref Errors); Console.Error.WriteLine($"{id} heartbeat: {ex.Message}"); }
        }
        while (await timer.WaitForNextTickAsync(ct));
    }
}
