using HomeBlaze.History.Abstractions;
using Microsoft.Data.Sqlite;
using SQLitePCL;

namespace HomeBlaze.History.Sqlite;

/// <summary>
/// A value sample queued for flush: its path, timestamp, the routed <see cref="Row"/>, and the column
/// kind plus ulong flag persisted into the partition's <c>paths</c> table.
/// </summary>
internal readonly record struct PendingSample(
    string Path, DateTimeOffset Timestamp, Row Row, ValueColumn Column, bool IsUlong, bool IsCorrection);

/// <summary>
/// Pure write SQL for the SQLite history engine: the batched <c>INSERT OR REPLACE</c> into a partition
/// file (with the path interning it depends on) and the moves insert. These helpers operate on
/// connections the engine opens and passes in; they never lock, never open or cache connections, and
/// hold no state. The engine calls them while holding its connection lock, and owns the pending buffers
/// plus the re-queue-on-failure orchestration.
/// </summary>
internal static class SqliteHistoryWriter
{
    private static ReadOnlySpan<byte> InsertSql =>
        "INSERT OR REPLACE INTO history (path_id, ts, value_long, value_double, value_json) VALUES (?, ?, ?, ?, ?);"u8;

    // Writes one partition's batch in a single transaction: each sample's row into history, keyed by
    // the integer id its path interns to in this same file. internedPaths holds the paths this connection
    // has interned or confirmed, with their stored kind, and is not the whole paths table; it is only
    // updated after the commit, so a rolled back batch leaves no id behind.
    //
    // The insert binds through the native statement rather than SqliteCommand, which allocates a data
    // reader, a binder per parameter and a box per value on every execution. The native step has no busy
    // retry, so the transaction must stay immediate: BeginTransaction() issues BEGIN IMMEDIATE through
    // SqliteCommand, whose retry waits out a lock another connection holds before any insert runs.
    public static void WritePartition(
        SqliteConnection connection, List<PendingSample> samples, Dictionary<string, InternedPath> internedPaths)
    {
        using var transaction = connection.BeginTransaction();
        var resolvedPaths = ResolvePaths(connection, transaction, samples, internedPaths);
        var pathIds = resolvedPaths ?? internedPaths;

        var database = connection.Handle!;
        Check(raw.sqlite3_prepare_v2(database, InsertSql, out var insert), database);
        using (insert)
        {
            foreach (var sample in samples)
            {
                Check(raw.sqlite3_bind_int64(insert, 1, pathIds[sample.Path].Id), database);
                Check(raw.sqlite3_bind_int64(insert, 2, EpochTicks.ToEpochTicks(sample.Timestamp)), database);
                Check(sample.Row.Long is { } longValue
                    ? raw.sqlite3_bind_int64(insert, 3, longValue)
                    : raw.sqlite3_bind_null(insert, 3), database);
                Check(sample.Row.Double is { } doubleValue
                    ? raw.sqlite3_bind_double(insert, 4, doubleValue)
                    : raw.sqlite3_bind_null(insert, 4), database);
                Check(sample.Row.Json is { } json
                    ? raw.sqlite3_bind_text16(insert, 5, json)
                    : raw.sqlite3_bind_null(insert, 5), database);

                Check(raw.sqlite3_step(insert), database);
                Check(raw.sqlite3_reset(insert), database);
            }
        }

        transaction.Commit();

        if (resolvedPaths is not null)
        {
            foreach (var (path, interned) in resolvedPaths)
            {
                internedPaths[path] = interned;
            }
        }
    }

    private static void Check(int result, sqlite3 database) => SqliteException.ThrowExceptionForRC(result, database);

    // Interns every path of the batch, unless internedPaths already holds each with its sample's kind
    // (every flush once the paths are known), in which case this returns null.
    private static Dictionary<string, InternedPath>? ResolvePaths(
        SqliteConnection connection, SqliteTransaction transaction, List<PendingSample> samples,
        Dictionary<string, InternedPath> internedPaths)
    {
        var allInterned = true;
        foreach (var sample in samples)
        {
            if (!internedPaths.TryGetValue(sample.Path, out var interned) ||
                interned.Column != sample.Column || interned.IsUlong != sample.IsUlong)
            {
                allInterned = false;
                break;
            }
        }

        if (allInterned)
        {
            return null;
        }

        // Resolve each path once per flush, and resolve it from that path's NEWEST sample rather than from
        // whichever arrived last.
        //
        // The pending list is in arrival order, so a device reporting late puts an older sample after a
        // newer one. Taking the kind from the last arrival then stored the superseded one, and a ulong
        // whose value had overflowed into value_json read back as JSON text instead of a number. Ordering
        // by timestamp makes the stored kind independent of the order the samples turned up in.
        // A tie goes to the later arrival, because that write replaces the earlier row at the same instant.
        var newestByPath = new Dictionary<string, PendingSample>(StringComparer.Ordinal);
        foreach (var sample in samples)
        {
            if (!newestByPath.TryGetValue(sample.Path, out var newest) || sample.Timestamp >= newest.Timestamp)
            {
                newestByPath[sample.Path] = sample;
            }
        }

        var resolvedPaths = new Dictionary<string, InternedPath>(StringComparer.Ordinal);
        foreach (var (path, newest) in newestByPath)
        {
            resolvedPaths[path] = InternPath(connection, transaction, newest);
        }

        return resolvedPaths;
    }

    // The id this partition interns a path to and the kind stored with it, registering the path on first
    // sight and refreshing its stored column kind when the property's type has changed. The stored kind is
    // the kind of the file's newest row for the path, which is what the reader routes on, so a batch only
    // rewrites it when its newest sample is at or after that row: a late sample of a superseded type must
    // not revert it.
    //
    // Read before write: an unconditional upsert would dirty a page for every path on every flush purely
    // to rewrite what was already there. The newest-row seek likewise only runs when the kind differs.
    private static InternedPath InternPath(
        SqliteConnection connection, SqliteTransaction transaction, PendingSample sample)
    {
        InternedPath? existing = null;

        using (var lookup = connection.CreateCommand())
        {
            lookup.Transaction = transaction;
            lookup.CommandText = "SELECT id, value_column, is_ulong FROM paths WHERE path = @path;";
            lookup.Parameters.AddWithValue("@path", sample.Path);

            using var reader = lookup.ExecuteReader();
            if (reader.Read())
            {
                existing = new InternedPath(reader.GetInt64(0), (ValueColumn)reader.GetInt64(1), reader.GetInt64(2) != 0);
            }
        }

        if (existing is { } stored)
        {
            if ((stored.Column != sample.Column || stored.IsUlong != sample.IsUlong) &&
                IsAtOrAfterNewestRow(connection, transaction, stored.Id, sample.Timestamp))
            {
                using var update = connection.CreateCommand();
                update.Transaction = transaction;
                update.CommandText =
                    "UPDATE paths SET value_column = @column, is_ulong = @is_ulong WHERE id = @id;";
                update.Parameters.AddWithValue("@column", (int)sample.Column);
                update.Parameters.AddWithValue("@is_ulong", sample.IsUlong ? 1 : 0);
                update.Parameters.AddWithValue("@id", stored.Id);
                update.ExecuteNonQuery();
                return new InternedPath(stored.Id, sample.Column, sample.IsUlong);
            }

            return stored;
        }

        using var register = connection.CreateCommand();
        register.Transaction = transaction;
        register.CommandText =
            "INSERT INTO paths (path, value_column, is_ulong) VALUES (@path, @column, @is_ulong);";
        register.Parameters.AddWithValue("@path", sample.Path);
        register.Parameters.AddWithValue("@column", (int)sample.Column);
        register.Parameters.AddWithValue("@is_ulong", sample.IsUlong ? 1 : 0);
        register.ExecuteNonQuery();

        using var assigned = connection.CreateCommand();
        assigned.Transaction = transaction;
        assigned.CommandText = "SELECT last_insert_rowid();";
        return new InternedPath((long)assigned.ExecuteScalar()!, sample.Column, sample.IsUlong);
    }

    // Whether timestamp is at or after the newest row this partition holds for the path id (true when
    // it holds none). Runs before the batch's inserts, so it only sees rows from earlier flushes.
    private static bool IsAtOrAfterNewestRow(
        SqliteConnection connection, SqliteTransaction transaction, long pathId, DateTimeOffset timestamp)
    {
        using var newest = connection.CreateCommand();
        newest.Transaction = transaction;
        newest.CommandText = "SELECT ts FROM history WHERE path_id = @path_id ORDER BY ts DESC LIMIT 1;";
        newest.Parameters.AddWithValue("@path_id", pathId);
        return newest.ExecuteScalar() is not long newestTicks ||
            EpochTicks.ToEpochTicks(timestamp) >= newestTicks;
    }

    // Persists queued moves into the metadata database in a single transaction. OR IGNORE because a
    // flush that fails re-queues its moves, so the same record can be offered twice.
    public static void WriteMoves(SqliteConnection movesConnection, IReadOnlyList<HistoryMove> moves)
    {
        using var transaction = movesConnection.BeginTransaction();
        using var insert = movesConnection.CreateCommand();
        insert.Transaction = transaction;
        insert.CommandText =
            "INSERT OR IGNORE INTO moves (ts, from_path, to_path) VALUES (@ts, @from, @to);";
        var tsParameter = insert.Parameters.Add("@ts", SqliteType.Integer);
        var fromParameter = insert.Parameters.Add("@from", SqliteType.Text);
        var toParameter = insert.Parameters.Add("@to", SqliteType.Text);

        foreach (var move in moves)
        {
            tsParameter.Value = EpochTicks.ToEpochTicks(move.Timestamp);
            fromParameter.Value = move.FromPath;
            toParameter.Value = move.ToPath;
            insert.ExecuteNonQuery();
        }

        transaction.Commit();
    }
}
