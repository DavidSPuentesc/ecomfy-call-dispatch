using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Dispatch.Infrastructure.Realtime;

public static class RealtimeServiceCollectionExtensions
{
    /// <summary>Registers the Realtime adapters. Filled in by WP4 (SseHub as IEventPublisher).</summary>
    public static IServiceCollection AddRealtime(this IServiceCollection services, IConfiguration configuration) => services;
}
