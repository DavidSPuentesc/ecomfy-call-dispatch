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
            await conn.ExecuteAsync(
                "truncate call_events, call_offers, calls, agent_products, agent_campaigns, agents, campaigns restart identity cascade");
            return Results.NoContent();
        });
    }
}
