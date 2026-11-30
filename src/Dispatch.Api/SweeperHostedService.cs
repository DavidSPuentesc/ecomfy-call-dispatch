using Dispatch.Application;

namespace Dispatch.Api;

/// <summary>Runs SweeperService (ring expiry, then the stale-agent reaper) every Dispatch:SweepIntervalMs.</summary>
/// <remarks>Each sweep is an atomic, leaderless UPDATE in the repository, so a late or doubled tick is harmless.</remarks>
public sealed class SweeperHostedService(IServiceScopeFactory scopes, DispatchOptions options, ILogger<SweeperHostedService> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(options.SweepIntervalMs));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                using var scope = scopes.CreateScope();
                await scope.ServiceProvider.GetRequiredService<SweeperService>().TickAsync(stoppingToken);
            }
            // Only host shutdown ends the loop; any other failure (including a timeout inside a sweep) waits for the next tick.
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                log.LogError(ex, "Sweep failed; retrying on the next tick.");
            }
        }
    }
}
