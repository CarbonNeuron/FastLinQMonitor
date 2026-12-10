using System.Text.Json;
using FastLinQMonitor.Contracts;
using Microsoft.Data.Sqlite;

namespace FastLinQMonitor.Web;

internal sealed record NodeStatus(NodeSnapshot Snapshot, DateTimeOffset ReceivedAt);

internal sealed class SnapshotStore(string path)
{
    private readonly string _connectionString = new SqliteConnectionStringBuilder { DataSource = path }.ToString();

    public async Task InitializeAsync()
    {
        await using var connection = await OpenAsync(CancellationToken.None);
        using var command = connection.CreateCommand();
        command.CommandText = """
            PRAGMA journal_mode=WAL;
            CREATE TABLE IF NOT EXISTS snapshot (
                node TEXT NOT NULL,
                captured INTEGER NOT NULL,
                received INTEGER NOT NULL,
                payload TEXT NOT NULL,
                PRIMARY KEY (node, captured)
            ) WITHOUT ROWID;
            CREATE INDEX IF NOT EXISTS snapshot_captured ON snapshot (captured);
            CREATE TABLE IF NOT EXISTS latest_snapshot (
                node TEXT NOT NULL PRIMARY KEY,
                captured INTEGER NOT NULL,
                received INTEGER NOT NULL,
                payload TEXT NOT NULL
            ) WITHOUT ROWID;
            INSERT OR IGNORE INTO latest_snapshot(node, captured, received, payload)
            SELECT snapshot.node, snapshot.captured, snapshot.received, snapshot.payload
            FROM snapshot
            JOIN (SELECT node, MAX(captured) AS captured FROM snapshot GROUP BY node) latest
              ON snapshot.node = latest.node AND snapshot.captured = latest.captured;
            """;
        await command.ExecuteNonQueryAsync();
    }

    public async Task<bool> WriteAsync(NodeSnapshot snapshot, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var connection = await OpenAsync(cancellationToken);
        using var transaction = connection.BeginTransaction();

        // History drives the Ethernet charts. Keep the full inventory in one latest row per node.
        var historical = snapshot with
        {
            Iscsi = null,
            Ports = snapshot.Ports.Select(port => port with { Placement = null, Details = null }).ToArray()
        };
        using var history = SnapshotCommand(connection, transaction, historical, now, """
            INSERT INTO snapshot(node, captured, received, payload)
            VALUES ($node, $captured, $received, $payload)
            ON CONFLICT(node, captured) DO NOTHING
            """);
        var inserted = await history.ExecuteNonQueryAsync(cancellationToken) == 1;
        if (inserted)
        {
            using var latest = SnapshotCommand(connection, transaction, snapshot, now, """
                INSERT INTO latest_snapshot(node, captured, received, payload)
                VALUES ($node, $captured, $received, $payload)
                ON CONFLICT(node) DO UPDATE SET
                    captured = excluded.captured, received = excluded.received, payload = excluded.payload
                WHERE excluded.captured > latest_snapshot.captured
                """);
            await latest.ExecuteNonQueryAsync(cancellationToken);
        }

        using var prune = connection.CreateCommand();
        prune.Transaction = transaction;
        prune.CommandText = """
            DELETE FROM snapshot WHERE captured < $cutoff;
            DELETE FROM latest_snapshot WHERE captured < $cutoff;
            """;
        prune.Parameters.AddWithValue("$cutoff", now.AddDays(-7).ToUnixTimeMilliseconds());
        await prune.ExecuteNonQueryAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return inserted;
    }

    public async Task<List<NodeStatus>> LatestAsync(CancellationToken cancellationToken)
    {
        await using var connection = await OpenAsync(cancellationToken);
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT payload, received FROM latest_snapshot ORDER BY node";
        var result = new List<NodeStatus>();
        await using var rows = await command.ExecuteReaderAsync(cancellationToken);
        while (await rows.ReadAsync(cancellationToken))
            result.Add(new(ReadSnapshot(rows), DateTimeOffset.FromUnixTimeMilliseconds(rows.GetInt64(1))));
        return result;
    }

    public async Task<List<NodeSnapshot>> HistoryAsync(string node, DateTimeOffset since, CancellationToken cancellationToken)
    {
        await using var connection = await OpenAsync(cancellationToken);
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT payload FROM snapshot WHERE node = $node AND captured >= $since ORDER BY captured";
        command.Parameters.AddWithValue("$node", node);
        command.Parameters.AddWithValue("$since", since.ToUnixTimeMilliseconds());
        var result = new List<NodeSnapshot>();
        await using var rows = await command.ExecuteReaderAsync(cancellationToken);
        while (await rows.ReadAsync(cancellationToken))
            result.Add(ReadSnapshot(rows));
        return result;
    }

    private static SqliteCommand SnapshotCommand(SqliteConnection connection, SqliteTransaction transaction,
        NodeSnapshot snapshot, DateTimeOffset now, string sql)
    {
        var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        command.Parameters.AddWithValue("$node", snapshot.NodeId);
        command.Parameters.AddWithValue("$captured", snapshot.CapturedAt.ToUnixTimeMilliseconds());
        command.Parameters.AddWithValue("$received", now.ToUnixTimeMilliseconds());
        command.Parameters.AddWithValue("$payload", JsonSerializer.Serialize(snapshot, TelemetryJson.Default.NodeSnapshot));
        return command;
    }

    private static NodeSnapshot ReadSnapshot(SqliteDataReader rows) =>
        JsonSerializer.Deserialize(rows.GetString(0), TelemetryJson.Default.NodeSnapshot)
        ?? throw new InvalidDataException("Stored snapshot was empty.");

    private async Task<SqliteConnection> OpenAsync(CancellationToken cancellationToken)
    {
        var connection = new SqliteConnection(_connectionString);
        try
        {
            await connection.OpenAsync(cancellationToken);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }
}
