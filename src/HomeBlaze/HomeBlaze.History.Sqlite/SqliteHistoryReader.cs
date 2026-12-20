using System.Collections.Immutable;
using HomeBlaze.History.Abstractions;
using Microsoft.Data.Sqlite;

namespace HomeBlaze.History.Sqlite;

/// <summary>
/// One leg's slice over a single existing partition file: the leg's path, the partition key, and the
/// intersection of the query window with the leg's validity, expressed in epoch ticks.
/// </summary>
internal readonly record struct ChainSegment(string Path, string PartitionKey, long FromTicks, long ToTicks);

/// <summary>The stored column kind and ulong flag for a path, read from a partition's <c>paths</c> table.</summary>
internal readonly record struct ColumnMeta(ValueColumn Column, bool IsUlong);

/// <summary>
/// The connection access the read helpers need, supplied by the engine: the open-partition and
/// metadata-connection delegates plus the partition layout (directory, interval, metadata key). The engine builds
/// this while holding its connection lock and passes it in; the delegates re-enter the engine lock when
/// they open or reuse a cached connection. This context never locks itself and never caches connections.
/// </summary>
internal readonly struct SqliteReadContext(
    string databaseDirectory,
    string metadataKey,
    Func<string, SqliteConnection?> openPartition,
    Func<SqliteConnection> openMetadata,
    Func<string, bool> isPathAbsent,
    Action<string> markPathAbsent)
{
    public string MetadataKey => metadataKey;

    // Reads skip an absent path instead of opening every partition again to find nothing.
    public bool IsPathAbsent(string path) => isPathAbsent(path);

    public void MarkPathAbsent(string path) => markPathAbsent(path);

    /// <summary>
    /// The partition's connection, or null when this build cannot read that file. Callers skip a null
    /// instead of failing, so an unreadable partition costs its own data rather than the whole query.
    /// </summary>
    public SqliteConnection? OpenPartition(string key) => openPartition(key);

    public SqliteConnection OpenMetadata() => openMetadata();

    public string PartitionFilePath(string key) => Path.Combine(databaseDirectory, key + ".db");

    public bool PartitionFileExists(string key) => File.Exists(PartitionFilePath(key));

    // Partition keys whose file already exists on disk (used by metadata and coverage queries).
    public IEnumerable<string> EnumeratePartitionFileKeys()
    {
        if (!Directory.Exists(databaseDirectory))
        {
            yield break;
        }

        foreach (var file in Directory.EnumerateFiles(databaseDirectory, "*.db"))
        {
            var key = Path.GetFileNameWithoutExtension(file);
            if (SqlitePartition.IsPartitionKey(key))
            {
                yield return key; // skip non-partition files such as the metadata database
            }
        }
    }

    // Existing partition files whose range overlaps [from, to), in ascending time order.
    //
    // Driven by what is on disk rather than by generating the configured interval's keys across the
    // window: after the interval is reconfigured the generated keys no longer name the existing files,
    // so every earlier partition silently read as empty.
    public IEnumerable<string> PartitionKeysOverlapping(DateTimeOffset from, DateTimeOffset to) =>
        PartitionRangesOverlapping(from, to).Select(entry => entry.Key);

    // PartitionKeysOverlapping with each key's inferred range, in the same order.
    public IEnumerable<(string Key, DateTimeOffset Start, DateTimeOffset End)> PartitionRangesOverlapping(
        DateTimeOffset from, DateTimeOffset to) =>
        EnumeratePartitionFileKeys()
            .Select(key => (Key: key, Range: SqlitePartition.InferredRange(key)))
            .Where(entry => entry.Range.Start < to && entry.Range.End > from)
            .OrderBy(entry => entry.Range.Start)
            .Select(entry => (entry.Key, entry.Range.Start, entry.Range.End));

    // Existing partition files starting at or before asOf with each file's inferred end in epoch ticks, latest
    // end first. Files overlap in time after the interval was made coarser, so a later start does not mean newer
    // rows: a look-back keeps the newest row found and stops at the first file ending at or before it.
    public IEnumerable<(string Key, long EndTicks)> PartitionsAtOrBeforeByEndDescending(DateTimeOffset asOf) =>
        EnumeratePartitionFileKeys()
            .Select(key => (Key: key, Range: SqlitePartition.InferredRange(key)))
            .Where(entry => entry.Range.Start <= asOf)
            .OrderByDescending(entry => entry.Range.End)
            .Select(entry => (entry.Key, EpochTicks.ToEpochTicks(entry.Range.End)));
}

/// <summary>
/// Pure read SQL for the SQLite history engine: raw queries, at-or-before look-back, move-chain
/// resolution, and column-metadata lookup. Bucketed aggregation lives in <see cref="SqliteBucketReader"/>,
/// which reuses this class's <see cref="ResolveChain"/> and <see cref="ResolveColumnMeta"/>. Every method
/// takes a <see cref="SqliteReadContext"/> (the engine's open-connection delegates plus partition layout)
/// and uses <see cref="SqliteValueRouting"/> for value mapping. These helpers never lock and never touch
/// the engine's connection cache; the engine calls them while holding its connection lock.
/// </summary>
internal static class SqliteHistoryReader
{
    public static HistorySeries QueryRaw(
        SqliteReadContext context, HistoryQuery query, CancellationToken cancellationToken)
    {
        var limit = query.MaxPoints + 1; // +1 overflow probe to detect truncation

        // Route through the move chain: for each leg, read its own path over the intersection of the
        // query range with the leg's [ValidFrom, ValidTo), then merge. With no moves this is a single
        // unbounded leg, identical to the pre-move single-path read.
        var rows = new List<(RawRow Row, bool IsUlong)>();
        foreach (var leg in ResolveChain(context, query.PropertyPath))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (context.IsPathAbsent(leg.Path))
            {
                continue;
            }

            var legFrom = query.From > leg.ValidFrom ? query.From : leg.ValidFrom;
            var legTo = query.To < leg.ValidTo ? query.To : leg.ValidTo;
            if (legFrom >= legTo)
            {
                continue;
            }

            var fromTicks = EpochTicks.ToEpochTicks(legFrom);
            var toTicks = EpochTicks.ToEpochTicks(legTo);

            // Resolved only once the leg has rows, so a window without rows does not walk the partitions outside it.
            bool? isUlong = null;

            foreach (var key in context.PartitionKeysOverlapping(legFrom, legTo))
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (!context.PartitionFileExists(key))
                {
                    continue;
                }

                var connection = context.OpenPartition(key);
                if (connection is null || ResolvePathId(connection, leg.Path) is not { } pathId)
                {
                    continue; // unreadable partition, or one that never saw the path
                }

                using var command = connection.CreateCommand();
                command.CommandText =
                    "SELECT ts, value_long, value_double, value_json FROM history " +
                    "WHERE path_id = @path_id AND ts >= @from AND ts < @to ORDER BY ts DESC LIMIT @limit;";
                command.Parameters.AddWithValue("@path_id", pathId);
                command.Parameters.AddWithValue("@from", fromTicks);
                command.Parameters.AddWithValue("@to", toTicks);
                command.Parameters.AddWithValue("@limit", limit);

                using var reader = command.ExecuteReader();
                while (reader.Read())
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    isUlong ??= ResolveIsUlong(context, leg.Path);
                    rows.Add((ReadRawRow(reader), isUlong.Value));
                }
            }
        }

        // Order descending across the union, take newest (MaxPoints + 1), detect truncation, return ascending.
        rows.Sort((left, right) => right.Row.Ticks.CompareTo(left.Row.Ticks));
        var truncated = rows.Count > query.MaxPoints;
        var kept = truncated ? rows.GetRange(0, query.MaxPoints) : rows;
        kept.Sort((left, right) => left.Row.Ticks.CompareTo(right.Row.Ticks));

        var points = kept.Select(entry => SqliteValueRouting.ToPoint(entry.Row, entry.IsUlong)).ToImmutableArray();
        return new HistorySeries(
            query.PropertyPath,
            points,
            truncated,
            ImmutableArray<HistoryCoverage>.Empty);
    }

    // Partitions ending at or before floor are not searched, so a caller that discards any sample older than
    // floor (the start of the coverage holding asOf) does not open every older partition when there is none.
    public static HistoryPoint? GetSampleAtOrBefore(
        SqliteReadContext context, string propertyPath, DateTimeOffset asOf, DateTimeOffset floor)
    {
        // Route through the move chain: walk legs from newest to oldest and return the first held value.
        // Only legs whose validity starts at or before asOf can hold the value; the older leg of a move is
        // capped at ValidTo - 1 tick (its half-open ceiling), mirroring InMemoryHistoryStore.
        foreach (var leg in ResolveChain(context, propertyPath))
        {
            if (leg.ValidFrom > asOf)
            {
                continue;
            }

            var ceiling = asOf < leg.ValidTo ? asOf : leg.ValidTo - new TimeSpan(1);
            var found = GetLegSampleAtOrBefore(context, leg.Path, ceiling, floor);
            if (found is { } row && EpochTicks.FromEpochTicks(row.Ticks) >= leg.ValidFrom)
            {
                return SqliteValueRouting.ToPoint(row, ResolveIsUlong(context, leg.Path));
            }
        }

        return null;
    }

    // With isComplete, a partition that cannot be read and can hold a newer sample fails the lookup instead of being skipped.
    public static HistoryPoint? GetLastNumericSampleBefore(
        SqliteReadContext context, string propertyPath, DateTimeOffset before, bool isComplete = false)
    {
        // Newest leg first, like GetSampleAtOrBefore; each leg only answers inside its own validity.
        foreach (var leg in ResolveChain(context, propertyPath))
        {
            if (leg.ValidFrom >= before)
            {
                continue;
            }

            var ceiling = before < leg.ValidTo ? before : leg.ValidTo;
            var found = GetLegNumericSampleBefore(context, leg.Path, ceiling, ResolveIsUlong(context, leg.Path), isComplete);
            if (found is { } point && point.Timestamp >= leg.ValidFrom)
            {
                return point;
            }
        }

        return null;
    }

    // The stored column kind and ulong flag for a (possibly moved) property: the first path along its chain
    // that the paths table knows. The SQLite equivalent of InMemoryHistoryStore.ResolveBuffer (which returns the
    // first buffer in the chain), used for the numeric-on-json-non-ulong guard and ulong-overflow folding.
    public static ColumnMeta? ResolveColumnMeta(SqliteReadContext context, List<HistoryChainLeg> chain)
    {
        foreach (var leg in chain)
        {
            if (ResolveColumnMetaForPath(context, leg.Path) is { } meta)
            {
                return meta;
            }
        }

        return null;
    }

    // The queried (current) path's move chain, resolved from the moves in the metadata database by the
    // same walk the in-memory engine uses, so both stores answer a moved path identically.
    public static List<HistoryChainLeg> ResolveChain(SqliteReadContext context, string currentPath) =>
        HistoryMoveChain.Resolve(ReadMoves(context), currentPath);

    // Reads every move from the metadata database into memory (the move set is small). Empty when it has no
    // rows or does not exist yet.
    private static List<HistoryMove> ReadMoves(SqliteReadContext context)
    {
        var result = new List<HistoryMove>();
        if (!File.Exists(context.PartitionFilePath(context.MetadataKey)))
        {
            return result; // no moves recorded yet -> single unbounded leg in ResolveChain
        }

        var connection = context.OpenMetadata();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT ts, from_path, to_path FROM moves;";
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            result.Add(new HistoryMove(
                EpochTicks.FromEpochTicks(reader.GetInt64(0)), reader.GetString(1), reader.GetString(2)));
        }

        return result;
    }

    // Newest row at or before asOf for a single path across its partitions ending after floor.
    private static RawRow? GetLegSampleAtOrBefore(
        SqliteReadContext context, string path, DateTimeOffset asOf, DateTimeOffset floor)
    {
        if (context.IsPathAbsent(path))
        {
            return null;
        }

        var asOfTicks = EpochTicks.ToEpochTicks(asOf);
        RawRow? newest = null;
        var newestTicks = long.MinValue;
        var floorTicks = EpochTicks.ToEpochTicks(floor);
        foreach (var (key, endTicks) in context.PartitionsAtOrBeforeByEndDescending(asOf))
        {
            if (endTicks <= newestTicks || endTicks <= floorTicks)
            {
                break; // this file and every later one only hold rows before the newest found or the floor
            }

            if (!context.PartitionFileExists(key))
            {
                continue;
            }

            var connection = context.OpenPartition(key);
            if (connection is null || ResolvePathId(connection, path) is not { } pathId)
            {
                continue; // unreadable partition, or one that never saw the path
            }

            using var command = connection.CreateCommand();
            command.CommandText =
                "SELECT ts, value_long, value_double, value_json FROM history " +
                "WHERE path_id = @path_id AND ts <= @asOf ORDER BY ts DESC LIMIT 1;";
            command.Parameters.AddWithValue("@path_id", pathId);
            command.Parameters.AddWithValue("@asOf", asOfTicks);

            using var reader = command.ExecuteReader();
            if (reader.Read() && reader.GetInt64(0) > newestTicks)
            {
                newest = ReadRawRow(reader);
                newestTicks = newest.Value.Ticks;
            }
        }

        return newest;
    }

    // The largest finite double: comparing ABS(v) against it rejects NULL, NaN and the infinities in one predicate.
    private const string MaximumFiniteSql = "1.7976931348623157e308";

    private const string LastNumericBeforeSql =
        "SELECT ts, " + SqliteValueRouting.NumericValueSql + " AS v FROM history " +
        "WHERE path_id = @path_id AND ts < @before AND ABS(" + SqliteValueRouting.NumericValueSql + ") <= " + MaximumFiniteSql +
        " ORDER BY ts DESC LIMIT 1;";

    private const string UlongLastNumericBeforeSql =
        "SELECT ts, " + SqliteValueRouting.UlongNumericValueSql + " AS v FROM history " +
        "WHERE path_id = @path_id AND ts < @before AND ABS(" + SqliteValueRouting.UlongNumericValueSql + ") <= " + MaximumFiniteSql +
        " ORDER BY ts DESC LIMIT 1;";

    // Newest row with a finite numeric value strictly before the given instant for a single path across its partitions.
    private static HistoryPoint? GetLegNumericSampleBefore(
        SqliteReadContext context, string path, DateTimeOffset before, bool isUlong, bool isComplete)
    {
        // A path is also remembered as absent when a partition that could not be read was skipped.
        if (!isComplete && context.IsPathAbsent(path))
        {
            return null;
        }

        var sql = isUlong ? UlongLastNumericBeforeSql : LastNumericBeforeSql;
        var beforeTicks = EpochTicks.ToEpochTicks(before);
        HistoryPoint? newest = null;
        var newestTicks = long.MinValue;
        foreach (var (key, endTicks) in context.PartitionsAtOrBeforeByEndDescending(before))
        {
            if (endTicks <= newestTicks)
            {
                break; // this file and every later one only hold rows before the newest found
            }

            if (!context.PartitionFileExists(key))
            {
                continue;
            }

            var connection = context.OpenPartition(key);
            if (connection is null && isComplete)
            {
                throw new IOException($"The history partition {key} cannot be read.");
            }

            if (connection is null || ResolvePathId(connection, path) is not { } pathId)
            {
                continue; // unreadable partition, or one that never saw the path
            }

            using var command = connection.CreateCommand();
            command.CommandText = sql;
            command.Parameters.AddWithValue("@path_id", pathId);
            command.Parameters.AddWithValue("@before", beforeTicks);

            using var reader = command.ExecuteReader();
            if (reader.Read() && reader.GetInt64(0) > newestTicks)
            {
                newestTicks = reader.GetInt64(0);
                newest = new HistoryPoint(EpochTicks.FromEpochTicks(newestTicks), reader.GetDouble(1), null);
            }
        }

        return newest;
    }

    // The id a partition interns a path to, or null when that partition never held the path.
    //
    // Ids are local to the file that assigned them, which is what keeps a partition self-describing and
    // independently deletable, so this is resolved per partition rather than once per query.
    public static long? ResolvePathId(SqliteConnection connection, string propertyPath)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT id FROM paths WHERE path = @path;";
        command.Parameters.AddWithValue("@path", propertyPath);
        return command.ExecuteScalar() is long id ? id : null;
    }

    private const string ColumnMetaSql =
        "SELECT p.value_column, p.is_ulong, " +
        "(SELECT h.ts FROM history h WHERE h.path_id = p.id ORDER BY h.ts DESC LIMIT 1) " +
        "FROM paths p WHERE p.path = @path;";

    // The stored column kind and ulong flag for a single path, read from the paths table (written at
    // flush time). Returns null when the path has never been written.
    //
    // Each file stores the kind of its newest row for the path (see SqliteHistoryWriter.InternPath), so
    // the file holding the path's newest row answers. Walked like the look-backs, latest end first: once a
    // file holds a row, the walk stops at the first file ending at or before it, so a single-interval store
    // reads one file. A file that knows the path but holds no row for it only answers when no file holds a
    // row, and then the first one walked wins.
    private static ColumnMeta? ResolveColumnMetaForPath(SqliteReadContext context, string propertyPath)
    {
        if (context.IsPathAbsent(propertyPath))
        {
            return null;
        }

        ColumnMeta? newest = null;
        var newestTicks = long.MinValue;
        foreach (var (key, endTicks) in context.PartitionsAtOrBeforeByEndDescending(DateTimeOffset.MaxValue))
        {
            if (endTicks <= newestTicks)
            {
                break; // this file and every later one only hold rows before the newest found
            }

            if (!context.PartitionFileExists(key))
            {
                continue;
            }

            var connection = context.OpenPartition(key);
            if (connection is null)
            {
                continue;
            }

            using var command = connection.CreateCommand();
            command.CommandText = ColumnMetaSql;
            command.Parameters.AddWithValue("@path", propertyPath);
            using var reader = command.ExecuteReader();
            if (!reader.Read())
            {
                continue; // a partition that never saw the path
            }

            var meta = new ColumnMeta((ValueColumn)reader.GetInt64(0), reader.GetInt64(1) != 0);
            if (reader.IsDBNull(2))
            {
                newest ??= meta;
            }
            else if (reader.GetInt64(2) > newestTicks)
            {
                newest = meta;
                newestTicks = reader.GetInt64(2);
            }
        }

        // Only a walk that found no row can end with nothing, and that walk visited every partition.
        if (newest is null)
        {
            context.MarkPathAbsent(propertyPath);
        }

        return newest;
    }

    private static bool ResolveIsUlong(SqliteReadContext context, string propertyPath) =>
        ResolveColumnMetaForPath(context, propertyPath)?.IsUlong ?? false;

    private static RawRow ReadRawRow(SqliteDataReader reader)
    {
        var ticks = reader.GetInt64(0);
        long? longValue = reader.IsDBNull(1) ? null : reader.GetInt64(1);
        double? doubleValue = reader.IsDBNull(2) ? null : reader.GetDouble(2);
        string? jsonValue = reader.IsDBNull(3) ? null : reader.GetString(3);
        return new RawRow(ticks, longValue, doubleValue, jsonValue);
    }
}
