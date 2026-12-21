using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Data.Sqlite;
using RentCare.Application.Interfaces;

namespace RentCare.Infrastructure.Offline;

/// <summary>
/// SQLite-backed offline cache + outbox for the MAUI app.
///   cache_items  : JSON snapshots of previously loaded data (my home, requests, worker jobs, notices, current user)
///   pending_ops  : writes captured while offline, replayed by <see cref="OfflineSyncService"/>
/// The schema is created on first use; the file lives in FileSystem.AppDataDirectory on device.
/// </summary>
public sealed class SqliteOfflineStore(string connectionString) : IOfflineStore
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };
    private readonly SemaphoreSlim _gate = new(1, 1);
    private bool _initialized;

    public static SqliteOfflineStore ForFile(string path) => new($"Data Source={path};Cache=Shared");

    public async Task InitializeAsync(CancellationToken ct = default)
    {
        if (_initialized) return;
        await using var c = await OpenAsync(ct);
        await ExecAsync(c, """
            CREATE TABLE IF NOT EXISTS cache_items (
                collection TEXT NOT NULL,
                item_key   TEXT NOT NULL,
                json       TEXT NOT NULL,
                updated_at TEXT NOT NULL,
                PRIMARY KEY (collection, item_key)
            );
            CREATE TABLE IF NOT EXISTS pending_ops (
                id             TEXT PRIMARY KEY,
                operation_type TEXT NOT NULL,
                entity_type    TEXT NOT NULL,
                entity_id      TEXT NULL,
                payload_json   TEXT NOT NULL,
                created_at     TEXT NOT NULL,
                attempts       INTEGER NOT NULL DEFAULT 0,
                last_error     TEXT NULL,
                completed_at   TEXT NULL
            );
            CREATE INDEX IF NOT EXISTS ix_pending_open ON pending_ops(completed_at, created_at);
            """, ct);
        _initialized = true;
    }

    public Task SaveAsync<T>(string collection, string key, T value, CancellationToken ct = default) =>
        SaveManyAsync(collection, [(key, value)], ct);

    public async Task SaveManyAsync<T>(string collection, IEnumerable<(string Key, T Value)> items, CancellationToken ct = default)
    {
        await InitializeAsync(ct);
        await _gate.WaitAsync(ct);
        try
        {
            await using var c = await OpenAsync(ct);
            await using var tx = (SqliteTransaction)await c.BeginTransactionAsync(ct);
            foreach (var (key, value) in items)
            {
                await using var cmd = c.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = """
                    INSERT INTO cache_items(collection, item_key, json, updated_at) VALUES ($c, $k, $j, $u)
                    ON CONFLICT(collection, item_key) DO UPDATE SET json = excluded.json, updated_at = excluded.updated_at;
                    """;
                cmd.Parameters.AddWithValue("$c", collection);
                cmd.Parameters.AddWithValue("$k", key);
                cmd.Parameters.AddWithValue("$j", JsonSerializer.Serialize(value, Json));
                cmd.Parameters.AddWithValue("$u", DateTimeOffset.UtcNow.ToString("O"));
                await cmd.ExecuteNonQueryAsync(ct);
            }
            await tx.CommitAsync(ct);
        }
        finally { _gate.Release(); }
    }

    public async Task<T?> GetAsync<T>(string collection, string key, CancellationToken ct = default)
    {
        await InitializeAsync(ct);
        await using var c = await OpenAsync(ct);
        await using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT json FROM cache_items WHERE collection = $c AND item_key = $k";
        cmd.Parameters.AddWithValue("$c", collection);
        cmd.Parameters.AddWithValue("$k", key);
        return await cmd.ExecuteScalarAsync(ct) is string json ? JsonSerializer.Deserialize<T>(json, Json) : default;
    }

    public async Task<IReadOnlyList<T>> GetAllAsync<T>(string collection, CancellationToken ct = default)
    {
        await InitializeAsync(ct);
        await using var c = await OpenAsync(ct);
        await using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT json FROM cache_items WHERE collection = $c ORDER BY updated_at DESC";
        cmd.Parameters.AddWithValue("$c", collection);
        var list = new List<T>();
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct)) list.Add(JsonSerializer.Deserialize<T>(reader.GetString(0), Json)!);
        return list;
    }

    public async Task<DateTimeOffset?> GetLastUpdatedAsync(string collection, CancellationToken ct = default)
    {
        await InitializeAsync(ct);
        await using var c = await OpenAsync(ct);
        await using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT MAX(updated_at) FROM cache_items WHERE collection = $c";
        cmd.Parameters.AddWithValue("$c", collection);
        return await cmd.ExecuteScalarAsync(ct) is string s ? DateTimeOffset.Parse(s) : null;
    }

    public async Task RemoveAsync(string collection, string key, CancellationToken ct = default)
    {
        await InitializeAsync(ct);
        await using var c = await OpenAsync(ct);
        await using var cmd = c.CreateCommand();
        cmd.CommandText = "DELETE FROM cache_items WHERE collection = $c AND item_key = $k";
        cmd.Parameters.AddWithValue("$c", collection);
        cmd.Parameters.AddWithValue("$k", key);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task ClearAsync(CancellationToken ct = default)
    {
        await InitializeAsync(ct);
        await using var c = await OpenAsync(ct);
        await ExecAsync(c, "DELETE FROM cache_items; DELETE FROM pending_ops;", ct);
    }

    public async Task EnqueueAsync(PendingOperation op, CancellationToken ct = default)
    {
        await InitializeAsync(ct);
        await using var c = await OpenAsync(ct);
        await using var cmd = c.CreateCommand();
        cmd.CommandText = """
            INSERT INTO pending_ops(id, operation_type, entity_type, entity_id, payload_json, created_at, attempts, last_error)
            VALUES ($id, $op, $et, $eid, $p, $at, $n, $err)
            """;
        cmd.Parameters.AddWithValue("$id", op.Id.ToString());
        cmd.Parameters.AddWithValue("$op", op.OperationType);
        cmd.Parameters.AddWithValue("$et", op.EntityType);
        cmd.Parameters.AddWithValue("$eid", (object?)op.EntityId?.ToString() ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$p", op.PayloadJson);
        cmd.Parameters.AddWithValue("$at", op.CreatedAt.ToString("O"));
        cmd.Parameters.AddWithValue("$n", op.Attempts);
        cmd.Parameters.AddWithValue("$err", (object?)op.LastError ?? DBNull.Value);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<IReadOnlyList<PendingOperation>> GetPendingAsync(CancellationToken ct = default)
    {
        await InitializeAsync(ct);
        await using var c = await OpenAsync(ct);
        await using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT id, operation_type, entity_type, entity_id, payload_json, created_at, attempts, last_error FROM pending_ops WHERE completed_at IS NULL ORDER BY created_at";
        var list = new List<PendingOperation>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
            list.Add(new PendingOperation(Guid.Parse(r.GetString(0)), r.GetString(1), r.GetString(2), r.IsDBNull(3) ? null : Guid.Parse(r.GetString(3)),
                r.GetString(4), DateTimeOffset.Parse(r.GetString(5)), r.GetInt32(6), r.IsDBNull(7) ? null : r.GetString(7)));
        return list;
    }

    public async Task MarkCompletedAsync(Guid operationId, CancellationToken ct = default)
    {
        await using var c = await OpenAsync(ct);
        await using var cmd = c.CreateCommand();
        cmd.CommandText = "UPDATE pending_ops SET completed_at = $at WHERE id = $id";
        cmd.Parameters.AddWithValue("$at", DateTimeOffset.UtcNow.ToString("O"));
        cmd.Parameters.AddWithValue("$id", operationId.ToString());
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task MarkFailedAsync(Guid operationId, string error, CancellationToken ct = default)
    {
        await using var c = await OpenAsync(ct);
        await using var cmd = c.CreateCommand();
        cmd.CommandText = "UPDATE pending_ops SET attempts = attempts + 1, last_error = $e WHERE id = $id";
        cmd.Parameters.AddWithValue("$e", error);
        cmd.Parameters.AddWithValue("$id", operationId.ToString());
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private async Task<SqliteConnection> OpenAsync(CancellationToken ct)
    {
        var c = new SqliteConnection(connectionString);
        await c.OpenAsync(ct);
        return c;
    }

    private static async Task ExecAsync(SqliteConnection c, string sql, CancellationToken ct)
    {
        await using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        await cmd.ExecuteNonQueryAsync(ct);
    }
}
