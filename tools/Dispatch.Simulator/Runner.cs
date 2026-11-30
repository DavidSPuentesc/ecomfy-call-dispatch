using System.Diagnostics;
using System.Globalization;
using System.Text.Json;

namespace Dispatch.Simulator;

internal sealed class Runner(Api api, Options options, int seed)
{
    private readonly string runId = Guid.NewGuid().ToString("N");
    private readonly string campaign = "SIM-" + Guid.NewGuid().ToString("N");
    private int sequence;
    private int errors;
    private readonly List<string> agents = [];

    public async Task Setup(int count, CancellationToken ct)
    {
        Api.Require(await api.Send("api/campaigns", new { id = campaign, name = "Simulator synthetic traffic" }, ct));
        for (var i = 0; i < count; i++)
        {
            var id = $"SIM-{runId}-{i:D4}";
            Api.Require(await api.Send("api/agents", new { id, name = $"Simulator {i}", campaigns = new[] { campaign }, products = new[] { "SYNTHETIC" }, profile = new { simulator = true } }, ct));
            Api.Require(await api.Send($"api/agents/{id}/status", new { status = "AVAILABLE" }, ct, HttpMethod.Patch));
            agents.Add(id);
        }
    }
    private async Task<string?> Incoming(bool duplicate, CancellationToken ct)
    {
        var number = Interlocked.Increment(ref sequence);
        var body = new { type = "call.incoming", providerCallId = $"SIM-{runId}-{number:D7}", from = "+13055550123", campaignId = campaign,
            product = "SYNTHETIC", occurredAt = TimeProvider.System.GetUtcNow(), providerConnectMs = 180 };
        try
        {
            var response = await api.Send("api/webhooks/telephony/simulated", body, ct);
            Api.Require(response);
            var callId = response.Body.GetProperty("callId").GetString()!;
            if (duplicate)
            {
                var repeat = await api.Send("api/webhooks/telephony/simulated", body, ct);
                Api.Require(repeat);
                if (!repeat.Body.GetProperty("duplicate").GetBoolean() || repeat.Body.GetProperty("callId").GetString() != callId)
                    Interlocked.Increment(ref errors);
            }
            return callId;
        }
        catch (HttpRequestException) { Interlocked.Increment(ref errors); return null; }
    }
    public async Task Run(bool simulate, CancellationToken ct)
    {
        var agentCount = options.Number("agents", 50, 1);
        var jitter = options.Number("notify-jitter-ms", 0);
        var disconnectRate = options.Rate("disconnect-rate", 0);
        var duplicateRate = options.Rate("dup-webhook-rate", 0);
        var profiles = options.Text("profiles", "fast").Split(',');
        if (profiles.Any(p => p is not ("fast" or "slow" or "selective" or "unstable" or "manual")))
            throw new ArgumentException("Unknown profile in --profiles.");
        var calls = options.Number("calls", 500, 1);
        var warmup = options.Number("warmup", 0);
        var ramp = options.Text("ramp", calls.ToString(CultureInfo.InvariantCulture)).Split(',').Select(n =>
            int.TryParse(n, out var value) && value > 0 ? value : throw new ArgumentException("Invalid --ramp.")).ToArray();
        var rateText = options.Text("rate", "5/s");
        if (!double.TryParse(rateText.EndsWith("/s", StringComparison.Ordinal) ? rateText[..^2] : rateText, CultureInfo.InvariantCulture, out var rate) || !double.IsFinite(rate) || rate <= 0 || rate > 10000)
            throw new ArgumentException("Invalid --rate (expected e.g. 5/s, maximum 10000/s).");
        var duration = options.Number("duration", 60, 1);
        await Setup(agentCount, ct);
        using var botsStop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var bots = agents.Select((id, i) => new Bot(api, id, profiles[i % profiles.Length], unchecked(seed + i), disconnectRate, jitter, simulate)).ToArray();
        var botTasks = bots.Select(b => b.Run(botsStop.Token)).ToArray();
        try
        {
            await Task.WhenAll(bots.Select(b => b.Ready.Task)).WaitAsync(TimeSpan.FromSeconds(30), ct);
            var rng = new Random(seed);
            if (warmup > 0)
            {
                var warmIds = await Batch(warmup, rng, duplicateRate, ct);
                await Settle(warmIds, ct);
                await Complete(warmIds, ct);
            }
            var reports = new List<object>();
            foreach (var size in simulate ? new[] { checked((int)Math.Ceiling(rate * duration)) } : ramp)
            {
                var startErrors = errors + bots.Sum(b => b.Errors);
                var watch = Stopwatch.StartNew();
                string[] ids;
                if (simulate)
                {
                    var sent = new List<Task<string?>>();
                    for (var i = 0; i < size; i++)
                    {
                        var remaining = TimeSpan.FromSeconds(i / rate) - watch.Elapsed;
                        if (remaining > TimeSpan.Zero) await Task.Delay(remaining, ct);
                        sent.Add(Incoming(rng.NextDouble() < duplicateRate, ct));
                    }
                    ids = (await Task.WhenAll(sent)).OfType<string>().ToArray();
                }
                else ids = await Batch(size, rng, duplicateRate, ct);
                var callsState = await Settle(ids, ct);
                watch.Stop();
                var latencies = callsState.Where(c => c.TryGetProperty("assignedAt", out var a) && a.ValueKind == JsonValueKind.String)
                    .Select(c => (c.GetProperty("assignedAt").GetDateTimeOffset() - c.GetProperty("receivedAt").GetDateTimeOffset()).TotalMilliseconds).Order().ToArray();
                var offers = callsState.Sum(c => c.GetProperty("offers").GetArrayLength());
                long? violations = null;
                var connectionString = options.Text("connection-string", Environment.GetEnvironmentVariable("ConnectionStrings__Postgres") ?? "");
                if (connectionString.Length > 0) violations = await Invariants.Check(connectionString, ct);
                var report = new
                {
                    seed, calls = size, observed = callsState.Length, agents = agentCount, warmup,
                    assigned = latencies.Length, statuses = callsState.GroupBy(c => c.GetProperty("status").GetString()!).ToDictionary(g => g.Key, g => g.Count()),
                    p50Ms = Percentile(latencies, .50), p95Ms = Percentile(latencies, .95), p99Ms = Percentile(latencies, .99),
                    elapsedSeconds = watch.Elapsed.TotalSeconds, throughputCallsPerSecond = ids.Length / watch.Elapsed.TotalSeconds,
                    offersPerCall = ids.Length == 0 ? 0 : (double)offers / ids.Length,
                    errors = errors + bots.Sum(b => b.Errors) - startErrors, invariantViolations = violations,
                    sqlChecked = violations.HasValue, cpuCount = Environment.ProcessorCount,
                    availableMemoryBytes = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes,
                    poolHint = "Server pool is configured at deployment; inspect transactionRetries and PostgreSQL waits. Client uses shared HttpClient.",
                    latencySource = "API assignedAt - receivedAt; throughput uses monotonic Stopwatch. Synthetic telephony."
                };
                reports.Add(report);
                Console.WriteLine($"calls | agents | assigned | p50 ms | p95 ms | p99 ms | calls/s | offers/call | errors | SQL violations");
                Console.WriteLine(FormattableString.Invariant($"{size} | {agentCount} | {latencies.Length} | {report.p50Ms:F2} | {report.p95Ms:F2} | {report.p99Ms:F2} | {report.throughputCallsPerSecond:F2} | {report.offersPerCall:F2} | {report.errors} | {violations?.ToString(CultureInfo.InvariantCulture) ?? "NOT CHECKED"}"));
                Console.WriteLine(JsonSerializer.Serialize(report));
                await Complete(ids, ct);
                if (report.errors > 0 || violations > 0) throw new InvalidOperationException("Run has errors or invariant violations.");
            }
            var output = options.Text("json", "");
            if (output.Length > 0) await File.WriteAllTextAsync(output, JsonSerializer.Serialize(reports, new JsonSerializerOptions { WriteIndented = true }), ct);
        }
        finally
        {
            botsStop.Cancel();
            await Task.WhenAll(botTasks);
            foreach (var id in agents)
                Api.Require(await api.Send($"api/agents/{id}/status", new { status = "OFFLINE" }, ct, HttpMethod.Patch));
        }
    }
    private async Task<string[]> Batch(int count, Random rng, double duplicateRate, CancellationToken ct)
    {
        var duplicates = Enumerable.Range(0, count).Select(_ => rng.NextDouble() < duplicateRate).ToArray();
        return (await Task.WhenAll(duplicates.Select(d => Incoming(d, ct)))).OfType<string>().ToArray();
    }
    private async Task<JsonElement[]> Settle(string[] ids, CancellationToken ct)
    {
        var pending = ids.ToHashSet();
        var result = new List<JsonElement>();
        var watch = Stopwatch.StartNew();
        while (pending.Count > 0)
        {
            foreach (var id in pending.ToArray())
            {
                var call = await api.Get($"api/calls/{id}", ct);
                if (call.GetProperty("status").GetString() is "RINGING" or "RECEIVED") continue;
                result.Add(call);
                pending.Remove(id);
            }
            if (watch.Elapsed > TimeSpan.FromSeconds(options.Number("settle-timeout", 90, 1)))
                throw new TimeoutException($"{pending.Count} calls did not settle.");
            if (pending.Count > 0) await Task.Delay(100, ct);
        }
        return result.ToArray();
    }
    private async Task Complete(IEnumerable<string> ids, CancellationToken ct)
    {
        foreach (var id in ids)
        {
            var call = await api.Get($"api/calls/{id}", ct);
            if (call.GetProperty("status").GetString() == "ASSIGNED")
                Api.Require(await api.Send($"api/calls/{id}/complete", new { agentId = call.GetProperty("assignedAgentId").GetString() }, ct));
        }
    }
    private static double? Percentile(double[] sorted, double percentile) => sorted.Length == 0 ? null : sorted[(int)Math.Ceiling(sorted.Length * percentile) - 1];

    public async Task Race(CancellationToken ct)
    {
        await Setup(options.Number("agents", 3, 2), ct);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var offered = agents.Select(_ => new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously)).ToArray();
        var ready = agents.Select(_ => new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously)).ToArray();
        var streams = agents.Select((id, i) => api.Stream(id, (type, data) =>
        {
            if (type == "offer.created") offered[i].TrySetResult(data.GetProperty("callId").GetString()!);
            return Task.CompletedTask;
        }, ready[i], stop.Token)).ToArray();
        try
        {
            await Task.WhenAll(ready.Select(r => r.Task)).WaitAsync(TimeSpan.FromSeconds(10), ct);
            var callId = await Incoming(false, ct) ?? throw new InvalidOperationException("Webhook failed.");
            var offers = await Task.WhenAll(offered.Select(o => o.Task)).WaitAsync(TimeSpan.FromSeconds(10), ct);
            if (offers.Any(id => id != callId)) throw new InvalidOperationException("Unexpected offer.");
            var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var arrived = new CountdownEvent(agents.Count);
            var claims = agents.Select(async id =>
            {
                arrived.Signal();
                await gate.Task.WaitAsync(ct);
                return await api.Send($"api/calls/{callId}/accept", new { agentId = id }, ct);
            }).ToArray();
            if (!arrived.IsSet) throw new InvalidOperationException("Barrier not ready.");
            gate.SetResult();
            var results = await Task.WhenAll(claims);
            foreach (var response in results) Console.WriteLine($"{(int)response.Status}: {response.Body}");
            Console.WriteLine(await api.Get($"api/calls/{callId}/events", ct));
            if (results.Count(r => (int)r.Status == 200) != 1 || results.Count(r => (int)r.Status == 409 && r.Body.GetProperty("error").GetProperty("code").GetString() == "ALREADY_TAKEN") != agents.Count - 1)
                throw new InvalidOperationException("Expected one winner and ALREADY_TAKEN for every loser.");
            await Complete(new[] { callId }, ct);
        }
        finally
        {
            stop.Cancel();
            try { await Task.WhenAll(streams); } catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
            foreach (var id in agents) Api.Require(await api.Send($"api/agents/{id}/status", new { status = "OFFLINE" }, ct, HttpMethod.Patch));
        }
    }
}
