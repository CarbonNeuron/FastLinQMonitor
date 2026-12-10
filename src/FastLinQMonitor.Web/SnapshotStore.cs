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
            """;
        await command.ExecuteNonQueryAsync();
    }

    public async Task<bool> WriteAsync(NodeSnapshot snapshot, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var connection = await OpenAsync(cancellationToken);
        using var transaction = connection.BeginTransaction();
        using var insert = connection.CreateCommand();
        insert.Transaction = transaction;
        insert.CommandText = """
            INSERT INTO snapshot(node, captured, received, payload)
            VALUES ($node, $captured, $received, $payload)
            ON CONFLICT(node, captured) DO NOTHING
            """;
        insert.Parameters.AddWithValue("$node", snapshot.NodeId);
        insert.Parameters.AddWithValue("$captured", snapshot.CapturedAt.ToUnixTimeMilliseconds());
        insert.Parameters.AddWithValue("$received", now.ToUnixTimeMilliseconds());
        insert.Parameters.AddWithValue("$payload", JsonSerializer.Serialize(snapshot, TelemetryJson.Default.NodeSnapshot));
        var inserted = await insert.ExecuteNonQueryAsync(cancellationToken) == 1;

        using var prune = connection.CreateCommand();
        prune.Transaction = transaction;
        prune.CommandText = "DELETE FROM snapshot WHERE captured < $cutoff";
        prune.Parameters.AddWithValue("$cutoff", now.AddDays(-7).ToUnixTimeMilliseconds());
        await prune.ExecuteNonQueryAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return inserted;
    }

    public async Task<List<NodeStatus>> LatestAsync(CancellationToken cancellationToken)
    {
        await using var connection = await OpenAsync(cancellationToken);
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT snapshot.payload, snapshot.received
            FROM snapshot
            JOIN (SELECT node, MAX(captured) AS captured FROM snapshot GROUP BY node) latest
              ON snapshot.node = latest.node AND snapshot.captured = latest.captured
            ORDER BY snapshot.node
            """;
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
