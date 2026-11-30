using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Dispatch.Infrastructure.Telephony;

public static class TelephonyServiceCollectionExtensions
{
    /// <summary>Registers the Telephony adapters. Filled in by WP4 (SimulatedProvider, provider event mappers).</summary>
    public static IServiceCollection AddTelephony(this IServiceCollection services, IConfiguration configuration) => services;
}
