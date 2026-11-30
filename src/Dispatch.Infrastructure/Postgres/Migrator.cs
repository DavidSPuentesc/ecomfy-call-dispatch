using Dapper;
using Dispatch.Application;
using Microsoft.Extensions.Hosting;

namespace Dispatch.Infrastructure.Postgres;

/// <summary>Applies the embedded db/migrations/*.sql in name order, once each. Safe to run from several processes.</summary>
public sealed class Migrator(PostgresDb db, IClock clock)
{
    public async Task MigrateAsync(CancellationToken ct = default)
    {
        await using var conn = await db.DataSource.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);
        // serializes concurrent migrators (two app instances, parallel test fixtures)
        await conn.ExecuteAsync("select pg_advisory_xact_lock(424242)", transaction: tx);
        await conn.ExecuteAsync(
            "create table if not exists schema_migrations (name text primary key, applied_at timestamptz not null)", transaction: tx);

        var applied = (await conn.QueryAsync<string>("select name from schema_migrations", transaction: tx)).ToHashSet();
        var assembly = typeof(Migrator).Assembly;
        foreach (var name in assembly.GetManifestResourceNames().Where(n => n.EndsWith(".sql", StringComparison.Ordinal)).Order(StringComparer.Ordinal))
        {
            if (applied.Contains(name)) continue;
            using var reader = new StreamReader(assembly.GetManifestResourceStream(name)!);
            await conn.ExecuteAsync(await reader.ReadToEndAsync(ct), transaction: tx);
            await conn.ExecuteAsync("insert into schema_migrations (name, applied_at) values (@name, @at)",
                new { name, at = clock.UtcNow }, tx);
        }
        await tx.CommitAsync(ct);
    }
}

/// <summary>Runs the migrator when the API starts, before it accepts requests.</summary>
internal sealed class MigrationHostedService(Migrator migrator) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken) => migrator.MigrateAsync(cancellationToken);

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
