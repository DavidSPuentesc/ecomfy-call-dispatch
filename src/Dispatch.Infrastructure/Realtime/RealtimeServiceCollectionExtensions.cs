using Dispatch.Application;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Dispatch.Infrastructure.Realtime;

public static class RealtimeServiceCollectionExtensions
{
    /// <summary>One in-memory SseHub per process, exposed as IEventPublisher, plus the metrics.tick coalescer.</summary>
    public static IServiceCollection AddRealtime(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton(new SseHub());
        services.AddSingleton<IEventPublisher>(sp => sp.GetRequiredService<SseHub>());
        services.AddHostedService<MetricsTicker>();
        return services;
    }
}
