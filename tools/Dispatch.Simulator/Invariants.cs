using Npgsql;

namespace Dispatch.Simulator;

internal static class Invariants
{
    // One read-only snapshot prevents false violations while claims commit concurrently.
    public static async Task<long> Check(string connectionString, CancellationToken ct)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(ct);
        await using var tx = await connection.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, ct);
        var checks = new Dictionary<string, string>
        {
            ["multiple_active_calls_per_agent"] = "select count(*) from (select assigned_agent_id from calls where status='ASSIGNED' group by assigned_agent_id having count(*)>1) x",
            ["multiple_winners"] = "select count(*) from (select call_id from call_offers where status='ACCEPTED' group by call_id having count(*)>1) x",
            ["accepted_offer_mismatch"] = "select count(*) from calls c where (c.assigned_agent_id is not null and (select count(*) from call_offers o where o.call_id=c.id and o.status='ACCEPTED' and o.agent_id=c.assigned_agent_id)<>1) or (c.assigned_agent_id is null and exists(select 1 from call_offers o where o.call_id=c.id and o.status='ACCEPTED'))",
            ["call_agent_mismatch"] = "select count(*) from calls c left join agents a on a.id=c.assigned_agent_id where c.status='ASSIGNED' and (a.current_call_id is distinct from c.id or a.status is distinct from 'BUSY')",
            ["agent_call_mismatch"] = "select count(*) from agents a left join calls c on c.id=a.current_call_id where a.current_call_id is not null and (c.status is distinct from 'ASSIGNED' or c.assigned_agent_id is distinct from a.id)",
            ["pending_offer_on_non_ringing_call"] = "select count(*) from call_offers o join calls c on c.id=o.call_id where o.status='PENDING' and c.status<>'RINGING'",
            ["busy_without_call"] = "select count(*) from agents where (status='BUSY') <> (current_call_id is not null)",
            ["pending_offer_for_unavailable_agent"] = "select count(*) from call_offers o join agents a on a.id=o.agent_id where o.status='PENDING' and a.status<>'AVAILABLE'",
            ["terminal_call_reopened"] = "select count(*) from call_events terminal join call_events later on later.call_id=terminal.call_id and later.id>terminal.id where terminal.type in ('call.completed','call.failed','call.abandoned','call.unanswered','call.no_agent') and later.type in ('call.ringing','call.assigned')"
        };
        long total = 0;
        foreach (var (name, sql) in checks)
        {
            await using var command = new NpgsqlCommand(sql, connection, tx);
            var count = (long)(await command.ExecuteScalarAsync(ct))!;
            Console.WriteLine($"{name}: {count}");
            total += count;
        }
        await tx.CommitAsync(ct);
        return total;
    }
}
