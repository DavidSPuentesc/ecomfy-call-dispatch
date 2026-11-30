using Dispatch.Application;
using Dispatch.Domain;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Dispatch.Infrastructure.Realtime;

/// <summary>Coalesces dashboard metrics: at most one metrics.tick every ~500 ms, and only after a change.</summary>
public sealed class MetricsTicker(SseHub hub, IServiceScopeFactory scopes, IClock clock, ILogger<MetricsTicker> log) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(500);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try { await TickAsync(stoppingToken); }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested) { log.LogWarning(ex, "metrics.tick failed; next tick retries."); }
        }
    }

    /// <summary>One tick; returns true if metrics were published. Public so tests drive it without timers.</summary>
    public async Task<bool> TickAsync(CancellationToken ct)
    {
        // Subscribers are checked first so a change is not consumed while nobody watches.
        if (!hub.HasDashboardSubscribers || !hub.TakeDirty()) return false;

        using var scope = scopes.CreateScope();
        var metrics = await scope.ServiceProvider.GetRequiredService<ICallRepository>().GetMetricsAsync(ct);
        hub.Publish(new DomainEvent(SseHub.MetricsTick, null, null, clock.UtcNow, metrics));
        return true;
    }
}
