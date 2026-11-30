using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Dispatch.Infrastructure.Postgres;

public static class PostgresServiceCollectionExtensions
{
    /// <summary>Registers the Postgres adapters. Filled in by WP2 (repositories, migrator, connection factory).</summary>
    public static IServiceCollection AddPostgresInfrastructure(this IServiceCollection services, IConfiguration configuration) => services;
}
