namespace Dispatch.Application;

/// <summary>A host may drive TickAsync explicitly or await RunAsync with its stopping token.</summary>
public sealed class SweeperService(ExpireRinging expiry, ReapStaleAgents reaper, IClock clock, DispatchOptions options)
{
    private TimeSpan? _lastSweep;

    public async Task TickAsync(CancellationToken ct = default)
    {
        if (options.SweepIntervalMs <= 0) throw new ArgumentOutOfRangeException(nameof(options));
        var now = clock.Monotonic();
        if (_lastSweep is { } last && now - last < TimeSpan.FromMilliseconds(options.SweepIntervalMs)) return;
        await expiry.ExecuteAsync(new(), ct);
        await reaper.ExecuteAsync(new(), ct);
        _lastSweep = now;
    }

    public async Task RunAsync(CancellationToken ct)
    {
        if (options.SweepIntervalMs <= 0) throw new ArgumentOutOfRangeException(nameof(options));
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(options.SweepIntervalMs));
        await TickAsync(ct);
        while (await timer.WaitForNextTickAsync(ct)) await TickAsync(ct);
    }
}
