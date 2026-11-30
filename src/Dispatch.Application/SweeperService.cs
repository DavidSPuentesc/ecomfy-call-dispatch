namespace Dispatch.Application;

/// <summary>
/// One sweep pass: ring expiry, then presence and reaper. The host (WP4) owns the timer
/// (Dispatch:SweepIntervalMs), catches and logs exceptions and keeps ticking, so one failed pass never stops the sweeper.
/// </summary>
public sealed class SweeperService(ExpireRinging expiry, ReapStaleAgents reaper)
{
    public async Task TickAsync(CancellationToken ct = default)
    {
        await expiry.ExecuteAsync(new(), ct);
        await reaper.ExecuteAsync(new(), ct);
    }
}
