using System.Data;
using Dispatch.Application;
using Npgsql;

namespace Dispatch.Infrastructure.Postgres;

/// <summary>Connection pool plus the one transaction wrapper every state change goes through.</summary>
public sealed class PostgresDb(NpgsqlDataSource dataSource)
{
    public const int MaxAttempts = 3;

    // columns are snake_case, C# properties PascalCase
    static PostgresDb() => Dapper.DefaultTypeMap.MatchNamesWithUnderscores = true;

    private long _retries;

    public NpgsqlDataSource DataSource => dataSource;

    /// <summary>Transactions aborted by 40P01/40001 (should stay 0 with the fixed lock order).</summary>
    public long TransactionRetries => Interlocked.Read(ref _retries);

    /// <summary>
    /// Runs <paramref name="work"/> in one READ COMMITTED transaction: commit on success, rollback on a business error.
    /// Deadlock or serialization failure retries the WHOLE transaction (never a 409), then RETRY_EXHAUSTED.
    /// </summary>
    public async Task<Result<T>> InTransactionAsync<T>(
        Func<NpgsqlConnection, NpgsqlTransaction, Task<Result<T>>> work, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await using var conn = await dataSource.OpenConnectionAsync(ct);
                await using var tx = await conn.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
                var result = await work(conn, tx);
                if (result.IsSuccess) await tx.CommitAsync(ct);
                else await tx.RollbackAsync(ct);
                return result;
            }
            catch (PostgresException e) when (e.SqlState is PostgresErrorCodes.DeadlockDetected or PostgresErrorCodes.SerializationFailure)
            {
                Interlocked.Increment(ref _retries);
                if (attempt == MaxAttempts)
                    return Result<T>.Fail(ErrorCodes.RetryExhausted, $"Transaction aborted {MaxAttempts} times ({e.SqlState}); retry the request.");
            }
        }
    }
}
