using Dispatch.Application;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Dispatch.Infrastructure.Postgres;

public static class PostgresServiceCollectionExtensions
{
    /// <summary>Registers the pool, both repositories and the startup migrator. Pool size comes from the connection string.</summary>
    public static IServiceCollection AddPostgresInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("Postgres")
            ?? throw new InvalidOperationException("ConnectionStrings:Postgres is not configured.");
        services.AddSingleton(_ => NpgsqlDataSource.Create(connectionString));
        services.AddSingleton<PostgresDb>();
        services.AddSingleton<Migrator>();
        services.AddSingleton<ICallRepository, PgCallRepository>();
        services.AddSingleton<IAgentRepository, PgAgentRepository>();
        services.AddHostedService<MigrationHostedService>();
        return services;
    }
}
