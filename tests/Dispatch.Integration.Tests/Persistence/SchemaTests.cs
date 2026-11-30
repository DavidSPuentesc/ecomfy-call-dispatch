using Dapper;
using Npgsql;

namespace Dispatch.Integration.Tests.Persistence;

/// <summary>Defense in depth: the schema rejects a double assignment even if application code were wrong.</summary>
[Collection(PgCollection.Name)]
public sealed class SchemaTests(PgFixture fixture)
{
    private const string Seed = """
        insert into campaigns (id, name) values (@c, 'c');
        insert into agents (id, name, status, created_at) values (@a, 'a', 'BUSY', '2026-11-28T22:00:00Z'), (@b, 'b', 'AVAILABLE', '2026-11-28T22:00:00Z');
        """;

    private const string InsertCall = """
        insert into calls (id, provider, provider_call_id, from_number, campaign_id, product, status, assigned_agent_id, received_at)
        values (@id, 'simulated', @pc, '+1', @c, 'P', @status, @agent, '2026-11-28T22:00:00Z')
        """;

    private static object Ids() => new { c = "S-" + Guid.NewGuid(), a = "A-" + Guid.NewGuid(), b = "B-" + Guid.NewGuid() };

    [Fact]
    public async Task db_rejects_second_assigned_call_for_same_agent()
    {
        dynamic ids = Ids();
        await using var conn = await fixture.DataSource.OpenConnectionAsync();
        await conn.ExecuteAsync(Seed, (object)ids);
        await conn.ExecuteAsync(InsertCall, new { id = Guid.NewGuid(), pc = Guid.NewGuid().ToString(), c = (string)ids.c, status = "ASSIGNED", agent = (string)ids.a });

        var error = await Assert.ThrowsAsync<PostgresException>(() =>
            conn.ExecuteAsync(InsertCall, new { id = Guid.NewGuid(), pc = Guid.NewGuid().ToString(), c = (string)ids.c, status = "ASSIGNED", agent = (string)ids.a }));

        Assert.Equal(PostgresErrorCodes.UniqueViolation, error.SqlState);
        Assert.Equal("ux_calls_one_active_per_agent", error.ConstraintName);
    }

    [Fact]
    public async Task db_rejects_second_winner_for_same_call()
    {
        dynamic ids = Ids();
        var callId = Guid.NewGuid();
        await using var conn = await fixture.DataSource.OpenConnectionAsync();
        await conn.ExecuteAsync(Seed, (object)ids);
        await conn.ExecuteAsync(InsertCall, new { id = callId, pc = Guid.NewGuid().ToString(), c = (string)ids.c, status = "RINGING", agent = (string?)null });
        const string offer = "insert into call_offers (call_id, agent_id, status, offered_at) values (@callId, @agent, 'ACCEPTED', '2026-11-28T22:00:00Z')";
        await conn.ExecuteAsync(offer, new { callId, agent = (string)ids.a });

        var error = await Assert.ThrowsAsync<PostgresException>(() => conn.ExecuteAsync(offer, new { callId, agent = (string)ids.b }));

        Assert.Equal(PostgresErrorCodes.UniqueViolation, error.SqlState);
        Assert.Equal("ux_call_offers_one_accepted", error.ConstraintName);
    }
}
