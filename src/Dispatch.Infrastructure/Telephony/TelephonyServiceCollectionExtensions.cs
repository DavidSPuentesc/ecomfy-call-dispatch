using Dispatch.Application;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Dispatch.Infrastructure.Telephony;

public static class TelephonyServiceCollectionExtensions
{
    /// <summary>Picks the outbound provider from Dispatch:Telephony:Provider and registers one webhook mapper per provider.</summary>
    public static IServiceCollection AddTelephony(this IServiceCollection services, IConfiguration configuration)
    {
        var provider = configuration["Dispatch:Telephony:Provider"] ?? "simulated";
        if (!string.Equals(provider, "simulated", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"Telephony provider '{provider}' is not implemented; the MVP only has 'simulated'.");

        var connectMs = configuration.GetValue("Dispatch:Telephony:Simulated:ConnectMs", 0);
        services.AddSingleton<ITelephonyProvider>(new SimulatedProvider(TimeSpan.FromMilliseconds(connectMs)));

        // Webhooks of every known provider are accepted; a Twilio/Telnyx mapper is one more line here.
        services.AddSingleton<IProviderEventMapper, SimulatedEventMapper>();
        return services;
    }
}
