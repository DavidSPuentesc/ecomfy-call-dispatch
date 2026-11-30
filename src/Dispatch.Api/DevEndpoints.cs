using Dapper;
using Npgsql;

namespace Dispatch.Api;

/// <summary>Development-only helpers for manual testing from the dashboard. Never mapped outside Development.</summary>
public static class DevEndpoints
{
    public static void MapDevEndpoints(this IEndpointRouteBuilder app)
    {
        // Wipes every business table so a manual test starts from zero. schema_migrations is kept.
        app.MapPost("/api/dev/reset", async (NpgsqlDataSource db, CancellationToken ct) =>
        {
            await using var conn = await db.OpenConnectionAsync(ct);
            // TRUNCATE takes its table locks one by one, so the dashboard's live metrics read can deadlock it (40P01): retry.
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    await conn.ExecuteAsync(
                        "truncate call_events, call_offers, calls, agent_products, agent_campaigns, agents, campaigns restart identity cascade");
                    return Results.NoContent();
                }
                catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.DeadlockDetected && attempt < 5) { }
            }
        });
    }
}
