using Dispatch.Application;

namespace Dispatch.Api;

/// <summary>Runs the ring-expiry sweep and the stale-agent reaper every Dispatch:SweepIntervalMs.</summary>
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
                var services = scope.ServiceProvider;
                var expired = await services.GetRequiredService<IUseCase<ExpireRingingCommand, IReadOnlyList<ExpiredCall>>>()
                    .ExecuteAsync(new ExpireRingingCommand(), stoppingToken);
                var reaped = await services.GetRequiredService<IUseCase<ReapStaleAgentsCommand, ReapResult>>()
                    .ExecuteAsync(new ReapStaleAgentsCommand(), stoppingToken);
                if ((expired.Error ?? reaped.Error) is { } error) log.LogWarning("Sweep returned {Code}: {Message}", error.Code, error.Message);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogError(ex, "Sweep failed; retrying on the next tick.");
            }
        }
    }
}
