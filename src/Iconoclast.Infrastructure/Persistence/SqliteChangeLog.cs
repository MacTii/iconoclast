using Iconoclast.Application.Abstractions;
using Iconoclast.Domain.Applications;
using Iconoclast.Domain.Changes;
using Microsoft.Data.Sqlite;

namespace Iconoclast.Infrastructure.Persistence;

internal sealed class SqliteChangeLog : IChangeLog
{
    private readonly string _connectionString;

    public SqliteChangeLog(string databasePath)
    {
        var dir = Path.GetDirectoryName(databasePath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        _connectionString = new SqliteConnectionStringBuilder { DataSource = databasePath }.ToString();
        EnsureSchema();
    }

    public async Task<long> AppendAsync(ChangeRecord record, CancellationToken ct = default)
    {
        await using var connection = await OpenAsync(ct);
        await using var cmd = connection.CreateCommand();
        cmd.CommandText =
            """
            INSERT INTO change_log
                (device_serial, package_name, action, target, previous_state, timestamp_utc, succeeded, detail, reverted)
            VALUES
                ($serial, $pkg, $action, $target, $prev, $ts, $ok, $detail, 0);
            SELECT last_insert_rowid();
            """;
        cmd.Parameters.AddWithValue("$serial", record.DeviceSerial);
        cmd.Parameters.AddWithValue("$pkg", record.PackageName);
        cmd.Parameters.AddWithValue("$action", (int)record.Action);
        cmd.Parameters.AddWithValue("$target", (object?)record.Target ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$prev", (int)record.PreviousState);
        cmd.Parameters.AddWithValue("$ts", record.TimestampUtc.ToString("o"));
        cmd.Parameters.AddWithValue("$ok", record.Succeeded ? 1 : 0);
        cmd.Parameters.AddWithValue("$detail", (object?)record.Detail ?? DBNull.Value);

        var id = (long)(await cmd.ExecuteScalarAsync(ct))!;
        return id;
    }

    public async Task<IReadOnlyList<ChangeRecord>> GetForDeviceAsync(string serial, CancellationToken ct = default)
    {
        await using var connection = await OpenAsync(ct);
        await using var cmd = connection.CreateCommand();
        cmd.CommandText =
            """
            SELECT id, device_serial, package_name, action, previous_state, timestamp_utc, succeeded, detail, reverted, target
            FROM change_log
            WHERE device_serial = $serial
            ORDER BY id DESC;
            """;
        cmd.Parameters.AddWithValue("$serial", serial);

        var result = new List<ChangeRecord>();
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            result.Add(new ChangeRecord
            {
                Id = reader.GetInt64(0),
                DeviceSerial = reader.GetString(1),
                PackageName = reader.GetString(2),
                Action = (ChangeAction)reader.GetInt32(3),
                PreviousState = (AppState)reader.GetInt32(4),
                TimestampUtc = DateTimeOffset.Parse(reader.GetString(5)),
                Succeeded = reader.GetInt32(6) != 0,
                Detail = reader.IsDBNull(7) ? null : reader.GetString(7),
                Reverted = reader.GetInt32(8) != 0,
                Target = reader.IsDBNull(9) ? null : reader.GetString(9)
            });
        }
        return result;
    }

    public async Task MarkRevertedAsync(long id, CancellationToken ct = default)
    {
        await using var connection = await OpenAsync(ct);
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = "UPDATE change_log SET reverted = 1 WHERE id = $id;";
        cmd.Parameters.AddWithValue("$id", id);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private async Task<SqliteConnection> OpenAsync(CancellationToken ct)
    {
        var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(ct);
        return connection;
    }

    private void EnsureSchema()
    {
        using var connection = new SqliteConnection(_connectionString);
        connection.Open();
        using var cmd = connection.CreateCommand();
        cmd.CommandText =
            """
            CREATE TABLE IF NOT EXISTS change_log (
                id              INTEGER PRIMARY KEY AUTOINCREMENT,
                device_serial   TEXT    NOT NULL,
                package_name    TEXT    NOT NULL,
                action          INTEGER NOT NULL,
                previous_state  INTEGER NOT NULL,
                timestamp_utc   TEXT    NOT NULL,
                succeeded       INTEGER NOT NULL,
                detail          TEXT,
                reverted        INTEGER NOT NULL DEFAULT 0
            );
            CREATE INDEX IF NOT EXISTS ix_change_log_device ON change_log (device_serial);
            """;
        cmd.ExecuteNonQuery();

        // Logs created before permission changes existed lack the target column. SQLite has no
        // ADD COLUMN IF NOT EXISTS, so check the table's columns first.
        using var columns = connection.CreateCommand();
        columns.CommandText = "SELECT COUNT(*) FROM pragma_table_info('change_log') WHERE name = 'target';";
        if ((long)columns.ExecuteScalar()! == 0)
        {
            using var migrate = connection.CreateCommand();
            migrate.CommandText = "ALTER TABLE change_log ADD COLUMN target TEXT;";
            migrate.ExecuteNonQuery();
        }
    }
}
