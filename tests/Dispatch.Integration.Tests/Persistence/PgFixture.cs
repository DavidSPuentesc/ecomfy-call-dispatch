using System.Diagnostics;
using Dapper;
using Dispatch.Application;
using Dispatch.Infrastructure.Postgres;
using Dispatch.Tests.Support;
using Npgsql;
using Testcontainers.PostgreSql;

namespace Dispatch.Integration.Tests.Persistence;

/// <summary>One real Postgres 16 per test run (Testcontainers), migrated once.</summary>
public sealed class PgFixture : IAsyncLifetime
{
    // repository connections are tagged so lock-order tests can count exactly the waiters they started
    public const string RepoAppName = "dispatch-repo";

    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:16").Build();

    public NpgsqlDataSource DataSource { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        await _container.StartAsync();
        DataSource = NpgsqlDataSource.Create($"{_container.GetConnectionString()};Application Name={RepoAppName};Maximum Pool Size=60");
        await new Migrator(new PostgresDb(DataSource), new FakeClock()).MigrateAsync();
    }

    public async Task DisposeAsync()
    {
        await DataSource.DisposeAsync();
        await _container.DisposeAsync();
    }

    /// <summary>A connection that is NOT counted as a repository waiter (holds locks, inspects pg_stat_activity).</summary>
    public async Task<NpgsqlConnection> OpenControlAsync()
    {
        var conn = new NpgsqlConnection($"{_container.GetConnectionString()};Application Name=test-control;Pooling=false");
        await conn.OpenAsync();
        return conn;
    }

    private static int _worlds;

    /// <summary>
    /// Each world's clock starts one day EARLIER than the previous one, so the global sweeps (expiry, offline, reaper)
    /// of a later test never see rows of earlier tests as stale: their timestamps are all in this clock's future.
    /// </summary>
    public World NewWorld() =>
        new(this, new FakeClock(new DateTimeOffset(2026, 11, 28, 22, 0, 0, TimeSpan.Zero).AddDays(-Interlocked.Increment(ref _worlds))));
}

[CollectionDefinition(Name)]
public sealed class PgCollection : ICollectionFixture<PgFixture>
{
    public const string Name = "postgres";
}

/// <summary>Fresh repositories + fake clock for one test, plus seeding and assertion helpers. Each call uses new ids.</summary>
public sealed class World(PgFixture fixture, FakeClock clock)
{
    public const string Product = "MEDICARE";
    public static readonly DispatchOptions Options = new();

    public FakeClock Clock { get; } = clock;
    public PostgresDb Db { get; } = new(fixture.DataSource);
    public PgCallRepository Calls => new(Db, Clock, Options);
    public PgAgentRepository Agents => new(Db, Clock, Options);
    public PgFixture Fixture => fixture;

    private static string NewId(string prefix) => $"{prefix}-{Guid.NewGuid():N}"[..(prefix.Length + 13)];

    public async Task<string> CampaignAsync()
    {
        var id = NewId("CMP");
        Ok(await Agents.CreateCampaignAsync(new(id, id), default));
        return id;
    }

    public async Task<string[]> AvailableAgentsAsync(string campaignId, int count)
    {
        var ids = new string[count];
        for (var i = 0; i < count; i++)
        {
            ids[i] = Ok(await Agents.RegisterAgentAsync(new(NewId("AGT"), "agent", [campaignId], [Product], null), default)).Id;
            Ok(await Agents.SetStatusAsync(new(ids[i], Domain.AgentStatus.AVAILABLE), default));
        }
        return ids;
    }

    public async Task<ReceiveCallResult> RingAsync(string campaignId, string? providerCallId = null) =>
        Ok(await Calls.ReceiveCallAsync(Incoming(campaignId, providerCallId ?? NewId("SIM")), Clock.UtcNow, default));

    public static ReceiveCallCommand Incoming(string campaignId, string providerCallId) =>
        new("simulated", providerCallId, "+13055550123", campaignId, Product, null, 180);

    public Task<Result<AcceptOfferResult>> AcceptAsync(Guid callId, string agentId) =>
        Calls.AcceptOfferAsync(new(callId, agentId), Clock.UtcNow, default);

    public static T Ok<T>(Result<T> result)
    {
        Assert.True(result.IsSuccess, $"expected success, got {result.Error}");
        return result.Value!;
    }

    public async Task<T> ScalarAsync<T>(string sql, object? args = null)
    {
        await using var conn = await fixture.DataSource.OpenConnectionAsync();
        return (await conn.ExecuteScalarAsync<T>(sql, args))!;
    }

    /// <summary>SQL check after a race: one accepted offer, the call and the agent point at each other, nothing left pending.</summary>
    public async Task AssertSingleWinnerAsync(Guid callId, string winner)
    {
        Assert.Equal(1L, await ScalarAsync<long>("select count(*) from call_offers where call_id = @callId and status = 'ACCEPTED'", new { callId }));
        Assert.Equal(winner, await ScalarAsync<string>("select assigned_agent_id from calls where id = @callId and status = 'ASSIGNED'", new { callId }));
        Assert.Equal(winner, await ScalarAsync<string>("select string_agg(id, ',') from agents where current_call_id = @callId", new { callId }));
        Assert.Equal(0L, await ScalarAsync<long>("select count(*) from call_offers where call_id = @callId and status = 'PENDING'", new { callId }));
    }
}

public static class Concurrency
{
    /// <summary>Runs every operation on its own thread, released together by a Barrier so they truly overlap.</summary>
    public static Task<T[]> RaceAsync<T>(IReadOnlyList<Func<Task<T>>> operations)
    {
        var barrier = new Barrier(operations.Count);
        return Task.WhenAll(operations.Select(op => Task.Run(() =>
        {
            if (!barrier.SignalAndWait(TimeSpan.FromSeconds(10))) throw new TimeoutException("race participants never met at the barrier");
            return op();
        })));
    }

    /// <summary>
    /// Blocks until <paramref name="count"/> repository connections are queued behind the holder's lock (directly, or
    /// behind an earlier waiter of the same queue: pg_blocking_pids chain). This proves an interleaving without sleeping;
    /// the timeout only makes a hang fail fast.
    /// </summary>
    public static async Task WaitForLockWaitersAsync(NpgsqlConnection holder, int count)
    {
        var watch = Stopwatch.StartNew();
        var holderPid = holder.ProcessID;
        while (true)
        {
            // pg_stat_activity is a per-transaction snapshot and the holder is inside its transaction: clear it every poll
            await holder.ExecuteAsync("select pg_stat_clear_snapshot()");
            var waiters = await holder.ExecuteScalarAsync<long>(
                """
                with recursive queue(pid) as (
                  select @holderPid
                  union
                  select a.pid from pg_stat_activity a join queue q on q.pid = any(pg_blocking_pids(a.pid))
                   where a.application_name = @app)
                select count(*) - 1 from queue
                """,
                new { holderPid, app = PgFixture.RepoAppName });
            if (waiters >= count) return;
            if (watch.Elapsed > TimeSpan.FromSeconds(10))
            {
                var activity = await holder.QueryAsync<string>(
                    "select concat_ws(' | ', state, wait_event_type, wait_event, left(query, 80)) from pg_stat_activity where application_name = @app",
                    new { app = PgFixture.RepoAppName });
                throw new TimeoutException($"expected {count} lock waiters behind pid {holderPid}; activity: {string.Join(" || ", activity)}");
            }
        }
    }
}
