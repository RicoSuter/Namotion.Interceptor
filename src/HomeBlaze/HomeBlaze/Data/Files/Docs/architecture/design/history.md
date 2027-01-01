---
title: Time-Series History
navTitle: History
status: Implemented
---

# Time-Series History Design

## Overview

The history system records eligible property changes for charts, historical queries, and AI tools. It is designed for both low-powered HomeBlaze installations and larger industrial deployments.

Each history store is an independent `[InterceptorSubject]` `BackgroundService`. It records and serves its own data, exposes immutable coverage information, and is discovered through the subject registry. A stateless merger combines the available stores. There is no central history coordinator.

The implemented stores are:

| Store | Default priority | Purpose |
|---|---:|---|
| In-Memory History | 100 | Full-resolution recent data and live edge |
| SQLite History | 50 | Durable local history |

A TimescaleDB store is planned as a lower-priority industrial tier. Snapshots and structural history are deferred.

## Architecture

Each store has two parts:

- A graph-free engine implementing `IHistoryStore`, operating on canonical property paths and typed values.
- A thin subject adapter that owns graph discovery, eligibility, path resolution, move detection, configuration, metrics, and the change queue.

The engine and adapter split keeps storage and query behavior testable without a HomeBlaze graph and makes future extraction into a generic library mechanical.

The package responsibilities are:

| Package | Responsibility |
|---|---|
| `HomeBlaze.History.Abstractions` | Store and recorder interfaces, query and result records, aggregations, column routing, bucket alignment, move-chain resolution, which properties have history and under which path, cross-store query planner and merger |
| `HomeBlaze.History` | Recording glue: change queue to engine, move detection, JSON values |
| `HomeBlaze.History.InMemory` | In-memory engine and subject |
| `HomeBlaze.History.Sqlite` | SQLite engine and subject |
| `HomeBlaze.History.Components` | History chart widget and property history dialog |
| `HomeBlaze.History.Components.Shared` | The chart that both draw, also for plugins |
| `HomeBlaze.History.Mcp` | `get_property_history` MCP tool |
| Store-specific `.Components` packages | Store configuration components |

`HomeBlaze.History.Abstractions` holds everything a consumer of history needs, so a plugin queries history without referencing an implementation package: it finds the stores with `GetHistoryStores`, checks a property with `HasHistory`, gets its path with `GetHistoryPath` and reads across the stores with `QueryHistoryAsync` and `GetValueAtAsync`. It references only `HomeBlaze.Abstractions`, for the state metadata and the path resolver. The store and query contracts themselves work on paths and values and use no graph type.

The MCP tool ships with the history packages rather than with `HomeBlaze.AI`, so installing history brings its tool along and the AI package does not reference the history stack. The host composes the two by registering the provider with `AddHomeBlazeMcpToolProvider`, which adds it to every HomeBlaze tool configuration.

## Store contract

```csharp
public interface IHistoryStore
{
    int Priority { get; }
    ImmutableArray<HistoryCoverage> CoverageRanges { get; }
    IReadOnlySet<string> SupportedAggregations { get; }

    bool IsRecording => true;

    Task<HistorySeries> QueryAsync(
        HistoryQuery query,
        CancellationToken cancellationToken);

    ValueTask<HistoryPoint?> GetSampleAtOrBeforeAsync(
        string propertyPath,
        DateTimeOffset asOf,
        CancellationToken cancellationToken);

    ValueTask<HistoryPoint?> GetLastNumericSampleBeforeAsync(
        string propertyPath,
        DateTimeOffset before,
        CancellationToken cancellationToken);
}

public readonly record struct HistoryCoverage(
    DateTimeOffset From,
    DateTimeOffset To);

public enum HistoryCalendarUnit { Day, Week, Month, Year }

public readonly record struct HistoryBucket
{
    public TimeSpan? FixedSize { get; }
    public HistoryCalendarUnit? CalendarUnit { get; }
    public TimeZoneInfo? TimeZone { get; }

    public static HistoryBucket Fixed(TimeSpan size);
    public static HistoryBucket Calendar(HistoryCalendarUnit unit, TimeZoneInfo timeZone);
    public static implicit operator HistoryBucket(TimeSpan size);
}

public record HistoryQuery(string PropertyPath, DateTimeOffset From, DateTimeOffset To)
{
    public HistoryBucket? Bucket { get; init; }
    public string Aggregation { get; init; } = HistoryAggregations.Last;
    public int MaxPoints { get; init; } = 10_000;
    public HistoryPoint? CarrySeed { get; init; }
}

public record HistorySeries(
    string PropertyPath,
    ImmutableArray<HistoryPoint> Points,
    bool IsTruncated,
    ImmutableArray<HistoryCoverage> CoverageRanges);
```

Queries require a non-empty path and aggregation, `From < To`, an optional bucket that is either a positive fixed size or a defined calendar unit, and a positive `MaxPoints`. The options are init properties, so compiled plugins still load when one is added. A compiled store ignores an option it does not know, so an option that changes the result needs a check like `SupportedAggregations`. A store that wraps another one copies the query with `with`, which keeps every option. Every entry point validates these invariants and honors cancellation.

`IsRecording` says whether the coverage of a store can still grow, which is the default. It is false for a finished import and for a store that was started disabled, has failed or has stopped. Whoever needs a complete history up to a time waits only for the stores that record.

`GetSampleAtOrBeforeAsync` is coverage-scoped: it returns null when `asOf` is not covered and never a sample older than the start of the coverage range containing it. `GetLastNumericSampleBeforeAsync` returns the newest finite numeric reading strictly before an instant regardless of coverage, for `Delta`, whose counter reading bridges coverage gaps.

Stores return the newest `MaxPoints` results in ascending timestamp order. `IsTruncated` is true when older results were omitted. `HistorySeries.CoverageRanges` describes effective coverage within the requested range. A bucketed merger result reports it from the start of its first bucket instead, see [Query semantics](#query-semantics).

## Coverage

Coverage is the basis for correct cross-store routing. It is not inferred from whether a particular property has samples.

Each `HistoryCoverage` is a half-open interval `[From, To)`. `CoverageRanges` is an immutable, ordered, non-overlapping snapshot. Empty intervals are omitted and touching or overlapping intervals are normalized.

A range means:

> The store was actively collecting its configured history stream throughout this interval and detected no loss.

The configured stream coalesces repeated updates to the same property within `BufferTimeMilliseconds`, keeping the oldest old value and newest new value. It is a time-series sampling policy, not an audit log of every setter invocation. After that policy is applied, no sample for a property inside a covered interval means that the property did not change. Coverage is intentionally store-wide and all-or-nothing. Per-property coverage would make routing and correctness dependent on a large and continuously changing metadata set.

Ranges are necessary because continuity can be lost independently of retention:

- An application or store restart creates a gap between the last successful coverage heartbeat and the next store session.
- A temporary database failure does not create a gap when every pending sample remains buffered and is later committed.
- A bounded pending queue overflow creates a gap from the first dropped change until persistence catches up and recording resumes.
- Retention trims or removes old portions of ranges.

The merger snapshots each store's immutable ranges once per query. Planning then uses those snapshots. It does not load ranges per property or per bucket. A persistent store may hold years of ranges, but the normal count is approximately the number of discontinuities, not the number of samples. For example, one daily restart over five years is about 1,800 small metadata rows.

### In-memory coverage

The in-memory store has at most one current range. Its initial lower bound is the later of store start and `now - MaxAge`.

`MaxPointsPerProperty` is an in-memory safety cap, not a query limit. Each property has its own bounded ring. A ring that has never discarded a sample does not narrow coverage because absence of an earlier sample still means no earlier change was observed. When any ring evicts data by age or capacity, a monotonic store-wide floor advances to the worst retained boundary across all properties.

The worst-case floor is deliberate. A quiet property may still have older physical samples, but the store can only claim the interval that is complete for every eligible property. The merger can ask a lower-priority persistent store for the older interval.

The store returns no coverage when its clock has not advanced past the range start. A backward wall-clock adjustment cannot reclaim already evicted history.

### SQLite coverage

SQLite persists raw history separately from coverage:

- Partition databases contain samples and per-path column metadata.
- The existing `moves.db` sidecar is the metadata database and contains both the `moves` table and the `coverage_ranges` table. Keeping the filename preserves existing move history.

Coverage rows use:

```sql
CREATE TABLE coverage_ranges (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    from_ts INTEGER NOT NULL,
    to_ts INTEGER NOT NULL,
    CHECK (from_ts < to_ts)
);
```

Each engine session begins a new durable range. Every successful flush updates a small coverage heartbeat even when no properties changed. This records healthy quiet periods and makes application downtime visible after restart. Coverage metadata is loaded once at engine construction and exposed through a cached immutable snapshot.

The public snapshot normalizes overlapping or touching rows. The durable rows remain session-oriented, which keeps writes simple and preserves outage boundaries.

SQLite never exposes coverage beyond an uncommitted engine sample, except for a correction (see [Starting samples](#starting-samples)). The immutable public snapshot is conservatively clipped at the earliest pending sample, pending move, or detected drop, even when a prior heartbeat extended farther. Both inputs to that clip (the durable ranges and the earliest uncommitted instant) are published independently, so reading coverage never waits behind a flush holding the connection lock. It extends durable coverage only after partition writes, move writes, and the metadata update succeed. On a transient failure, the batch is put back at the front of the queue and retried. `INSERT OR REPLACE` makes sample retries idempotent.

A fixed limit of `100_000` bounds the samples waiting for durable persistence. This is a memory safety valve, not a tuning knob, so it is not exposed as configuration. Once the combined pending and in-flight count reaches the limit:

1. New samples are dropped and `DropCount` increments.
2. Dropping continues while the accepted backlog is drained.
3. The existing coverage range ends at the first dropped change.
4. A successful drain ends drop mode.
5. The next healthy period starts a new coverage range.

This policy keeps memory bounded, does not block the property-change hot path, and never claims completeness over lost changes.

The subject constructs the engine, installs its change subscription, and only then calls `BeginCoverageSession`, so no change can fall inside claimed coverage without reaching the engine. During graceful shutdown SQLite performs a final bounded engine flush. This persists samples that already reached the engine, but `ChangeQueueProcessor` currently provides no contract for draining its coalescing queue when service cancellation begins.

Retention removes complete partition files whose interval is older than `now - MaxAge`. It also removes or clamps coverage rows at that cutoff. Coverage does not depend on finding a sample near either boundary, so a quiet store remains honestly covered.

## Recording

`HistoryEligibility.HasHistory()` is the single predicate used by recording and UI discovery. A property is eligible when it:

- has `[State]`, does not set `IsHistorized = false` and publishes its changes;
- does not contain subjects;
- uses a supported scalar type, or a type marked `[Historizable]`.

Supported values route through one shared column decision:

| Types | Storage |
|---|---|
| `double`, `float`, `decimal` | `value_double` |
| signed and unsigned integers, `bool` | `value_long` |
| `string`, enum | `value_json` |
| a `[Historizable]` type, such as `GeoCoordinate` | `value_json`, as a JSON object |

The recorder serializes a `[Historizable]` value by its declared property type, for example `{"latitude":47.3769,"longitude":8.5417}`, and hands the engine a `JsonElement`, so the engines never see the type. Which members are stored, and the rules a historizable type must follow (no secret members, immutable, add members instead of renaming), are stated on `HistorizableAttribute`. History never deserializes a stored value into its type, so every stored row stays readable. NaN and infinities are stored as the strings "NaN", "Infinity" and "-Infinity"; a value that cannot be serialized is recorded as null, with a warning logged once per path and store, since each store has its own recorder. Raw queries return the stored objects, and bucketed queries support `Last`, `First` and `Count`.

`ulong` values above `long.MaxValue` spill into `value_json` and are folded back into numeric reads. SQLite also archives exact decimal JSON text while exposing decimals as `double` for charting and aggregation.

Only strings and `[Historizable]` values are unbounded. A JSON value larger than `MaxJsonSize` records an oversize placeholder with its original serialized size, preserving the timeline without retaining an arbitrary payload.

The subject adapter resolves each canonical subject path and caches the last path per `(subject, property)`. Structural lifecycle changes invalidate the resolver cache. The storage engines only see complete property path strings.

### Starting samples

History records changes, so each store also records the current value of every eligible property once: when its recording starts, and for a subject that is attached while it records. This makes a value known from the start of each coverage session. A property that is neither intercepted nor derived reports no changes and is left out.

- The sample gets the time at which recording started or the subject was attached, not the older time of the value, because nothing was recorded in between. A value that was written since then gets the time of that write, which is the time of its change sample, so both are one sample. A write time in the future is not used.
- A change whose source measured it before that time is recorded at its own time and replaces the starting sample as well. Otherwise the starting sample would look newer than the value that followed it. This ends with the first sample after that time, which is newer than any such value, and when the subject moves, because its new path can have belonged to another subject at that time. A device whose clock is always behind, such as an unset one, therefore shows the value that it reported last since the start.
- Such a replacement is recorded with `TryRecordCorrection`. It is the exception to the rule that SQLite never exposes coverage beyond an uncommitted sample: coverage stays, and queries return the replaced value until the flush.
- A null and a value that may never have been set are not recorded, so the default of a property that no device has reported yet does not appear as a reading. A stored value counts as set when it has a write time. A derived value, and a value written while its subject had no context, such as by a hub that fills a new device before it adds it, count as set only when they differ from the default of the property type: `false` counts for a `bool?` and not for a `bool`.
- The values are read before the next periodic sweep (in-memory) or flush (SQLite), so a value that is replaced before then is not recorded. A subject without a path waits until it has one, and its values count from the last check without a path.
- `Count`, `Sum`, `SampleAverage` and `StandardDeviation` include starting samples like any other sample.

## Move tracking

Move support remains local to every store. When a subject is renamed or reparented, the adapter compares the newly resolved path with the last path for that subject and property. It records:

```text
MoveRecord(change timestamp, old property path, new property path)
```

The per-property cache is required so that the first changed sibling does not consume move detection for every other history property.

SQLite stores moves in the `moves` table in its metadata database, currently named `moves.db` for compatibility. In-memory stores keep them in memory. Queries walk move records backwards from the current path, guard against cycles, and time-scope every path leg to its valid interval. `QueryAsync`, `GetSampleAtOrBeforeAsync` and `GetLastNumericSampleBeforeAsync` all follow the chain, so the merger does not need move-specific logic.

Move detection uses runtime object identity. Moves performed while HomeBlaze is stopped cannot be inferred after restart.

## Query semantics

A null bucket requests raw samples. A non-null bucket requests one point per bucket. A fixed bucket is epoch-aligned: alignment uses floor division anchored at the Unix epoch and is correct for timestamps before and after the epoch. A calendar bucket (`Day`, `Week`, `Month` or `Year`) starts at the local period starts in a time zone, with weeks starting Monday, so its length varies with the calendar and daylight saving time. A period starts at the earliest instant whose local date is on or after the period's first date: local midnight, the transition when the clocks skip midnight, or the earlier instant when midnight occurs twice. A period the clocks skip entirely, such as a day lost to a date line change, has no bucket. Buckets partition time by these start instants, so every instant falls into exactly one bucket, including the hour a fall-back across midnight repeats. The boundaries are computed only with UTC to local conversions, because .NET answers the local to UTC questions inconsistently around some transitions. SQLite has no constant width to group a calendar bucket by, so it queries calendar buckets one bucket at a time within each partition the bucket overlaps.

Empty bucket behavior is:

| Aggregation | Empty bucket |
|---|---|
| `Count` | `0` |
| `Last` | carried value, or null when unknown |
| `TimeWeightedAverage` | carried value integrated over known duration, or null when unknown |
| `Integral` | carried value times the known duration, or null when unknown |
| `Delta` | `0` when a counter reading is held, else null |
| Other aggregations | null |

Bucketed merger results include the complete newest bucket grid, subject to `MaxPoints`. Planning and store aggregation start at the first bucket that can appear in that output, so a multi-year request with a small point budget does not enumerate every older bucket. Buckets that no store covers at all are explicit null points. This lets the chart render gaps without guessing whether an omitted point means no data or truncation. The coverage of a bucketed merger result spans the same grid: it starts at the first bucket start rather than at `From`, because the oldest bucket aggregates from its own start, and within each bucket it is what that bucket's owner covers. A raw result's coverage stays within `[From, To)`.

Direct store queries apply the same coverage rule. A bucket is measured over `[bucket start, min(bucket end, To))` intersected with that store's coverage. A bucket with no covered part is null and clears carried state, except for `Delta`, whose counter reading survives it. A partly covered bucket is aggregated over its covered part: every aggregation uses only the covered samples and covered time, so `Count`, `Sum` and `Integral` cover only that part and are lower bounds for the whole bucket. Ending at `To` is not a coverage gap, but starting before `From` is measured like any other bucket, so an oldest bucket whose coverage starts between its start and `From` is partly covered. The MCP tool lists the partly covered buckets in `coverage.partial`, and the history dialog and the `HistoryChart` widget show a `Count`, `Sum` or `Integral` bucket recorded for less than 99 % of it as a gap (see [UI and MCP](#ui-and-mcp)).

A held value never crosses a coverage gap, inside a bucket or between buckets. It is unknown at every coverage start until the first sample after it, and it is cleared at every coverage end, so `Last`, `TimeWeightedAverage` and `Integral` never synthesize values through a restart or drop gap. When `MaxPoints` clips older buckets, the store's coverage-scoped look-back at the clipped boundary replaces any `CarrySeed`, and a null look-back clears it. `Delta` is the exception: its seed is replaced by the last numeric reading before the first kept bucket, wherever it lies.

Numeric aggregations on JSON properties throw `HistoryAggregationNotSupportedException`. Aggregation identifiers are PascalCase strings so stores can add capabilities without changing a closed enum:

| Identifier | Meaning |
|---|---|
| `Last` | newest sample in the bucket, else the carried value (the UI default for non-numeric properties) |
| `First` | oldest sample in the bucket |
| `TimeWeightedAverage` | each value weighted by how long it held (the UI default for numeric properties, labeled "Average") |
| `SampleAverage` | count-weighted mean (labeled "Sample Average") |
| `Minimum`, `Maximum`, `Sum` | numeric reductions over the bucket's samples |
| `Count` | number of samples in the bucket |
| `StandardDeviation` | sample standard deviation, null for fewer than two values |
| `Integral` | each value times how long it held, in the value's unit times hours, so a series in W yields Wh per bucket; see [Integral](#integral) |
| `Delta` | Increase of a cumulative counter per bucket: every step between consecutive numeric samples, starting from the newest reading before the bucket. A drop below half of the previous reading counts as a restart from zero, so the whole new reading is added; a smaller drop counts as a step back, adds nothing, and the following steps count from the lower reading. Null, NaN and infinite readings are skipped, so the step goes from the last reading before them to the first one after them. The reading survives coverage gaps, in a store and across stores, because a counter keeps counting while nothing records it; a partly covered bucket is therefore not nulled. A bucket with no samples is 0 when a reading is held and null otherwise; a fully uncovered bucket is null, and the increase during it is attributed to the next bucket with samples. The MCP tool only accepts it for properties whose State attribute has `IsCumulative`, and the history dialog and the `HistoryChart` widget offer it only for them. The dialog draws it as bars, and so does the widget with `Kind=Auto` (the default) when every line shows a total, or with `Kind=Bar` or `Kind=StackedBar`. |

`HistoryAggregations.AlwaysAvailable` is `{ Last, Count }`; the capability check skips those.

## Cross-store merge

The merger orders stores by descending priority and snapshots coverage once. It uses two planners:

- Raw queries use coverage subtraction. Higher-priority ranges claim their overlap first and lower-priority stores fill uncovered pieces.
- Bucketed queries assign each bucket to one store that supports the aggregation: the highest-priority store covering the whole bucket, otherwise the store covering most of it, with ties going to priority. For `Last`, `TimeWeightedAverage` and `Integral`, a partial store covering the bucket start wins over any that does not, because only it can carry the held value into the bucket; the largest overlap then decides among the stores covering the start. A bucket is never split across stores, avoiding invalid combinations such as an average of averages. The newest bucket is clipped to the end of the requested range for both purposes, so it is still served when the range ends mid-bucket and its point never aggregates samples from after that end.

Consecutive buckets with the same owner become one store query. A bucket that no store covers at all breaks the segment; a gap inside an owned bucket does not, because the store applies the partial-bucket rule itself.

Point budgets favor the newest data. Non-carry queries execute newest-first with the remaining budget. Bucketed planning already starts at the newest buckets that fit the budget, so carry-dependent queries and `Delta` serve every planned segment, oldest to newest, to thread state correctly.

For `Last`, `TimeWeightedAverage` and `Integral` (`HistoryAggregations.IsCarryDependent`), the merger resolves a value held at the start of each contiguous served region. It threads that value across adjacent segments. It does not carry across an uncovered interval. After each segment it asks for the last raw event rather than using an aggregate point as the next carry. The carry is threaded into the next segment only while the previous owner's coverage reaches the boundary; otherwise it is resolved again at the next segment's start. When the owner's coverage restarts inside a segment and no event follows the restart, the carry is cleared.

A held value is resolved across stores. The lookup takes the newest sample at or before the instant, the first hit in priority order. A store whose coverage holds the instant without a sample vouches that the value did not change since that coverage range started, so the lookup continues just before the earliest such start, in the stores that cover that instant, until one has a sample or none covers it. A store is asked only when its coverage holds the instant before its lookup, and vouches only when it still does after the lookup, from the range start read then, so coverage that a flush publishes during the lookup never vouches for an instant the lookup did not search. The value is therefore found across coverage that adjoins or overlaps, such as the in-memory store at the live edge and the persistent store up to its last flush, but never across a gap. The state timeline's value at its window start, the `Last`, `TimeWeightedAverage` and `Integral` carries, the outcome and message of a run on the page of an automation, and the run count before that page's window all use this lookup; the run count is found across stores so that the first count sample in the window can be listed as a run.

For `Delta`, the merger passes each segment the counter reading it starts from as `CarrySeed`. The first segment gets the newest numeric reading any store holds before it, which is not necessarily the first hit in priority order, because the stores cover different times. Each later segment gets the last reading the previous segment consumed: the previous owner's newest reading inside the previous segment, or the previous segment's own seed when the owner recorded none there. A reading another store holds inside the previous segment was never consumed, since a segment aggregates only its owner's covered samples, so seeding from it would lose the increase up to it. When there is no such reading, the seed falls back to the newest one across stores. The seed survives uncovered intervals between segments, like the reading inside a store.

Query errors propagate. A failed store must not look like an empty store.

## Time-weighted average

`TimeWeightedAverage` uses step interpolation, also called last observation carried forward. A value holds until the next event.

For each bucket:

```text
sum(value * known duration) / sum(known duration)
```

An explicit null event clears the held value, and so does NaN, which SQLite stores as JSON. Unknown intervals contribute to neither the numerator nor the denominator. A later numeric event establishes a known value again. A bucket's integral spans its measured part (see [Query semantics](#query-semantics)), so it ends at `To` when the range ends inside it.

In-memory integrates directly over its ordered buffer. SQLite streams one ascending event sequence across move legs and partition files, reading only covered windows, and the ordered event scan integrates the held value itself, one coverage window at a time. It keeps only the pending prior event plus bucket partials, so sample memory is constant and it does not use SQLite `ATTACH`. This also avoids SQLite's attached-database limit for long queries.

The parity test suite feeds identical cases to both engines. Any future TimescaleDB fast path must preserve the same explicit-null and carry semantics.

## Integral

`Integral` is the numerator of the time-weighted average on its own: each value times how long it held, with the same step interpolation, carry, explicit-null and coverage rules, so both stores compute it in the same integration pass.

```text
sum(value * known duration in hours)
```

It turns a power into energy per bucket where no energy counter exists, such as a computed grid import power: a series in W yields Wh. The result is in the value's unit times hours, so the MCP tool and the charts accept it only for a unit with an hour-based counterpart (`HistoryIntegralUnits`): W to Wh, kW to kWh, VA to VAh, var to varh, A to Ah, mm/h to mm and km/h to km. A unit without one, including no unit, is refused rather than labeled with a unit that does not exist. A text or JSON property throws `HistoryAggregationNotSupportedException`, like every numeric aggregation.

Unknown time adds nothing: time no store recorded, time before the first sample of a coverage session, and time after an explicit null or NaN. A bucket with such time is a lower bound, and a bucket whose value was never known is null. Each `Integral` point is a `HistoryIntegralPoint` that carries this known duration, so a caller can tell a complete bucket from a lower bound, also when recording ran but the value was null, which coverage cannot show. A bucket with no covered part is a plain null `HistoryPoint`.

The result is only as accurate as the series was sampled. Step interpolation is exact for what history recorded, since a change-driven series holds each value until the next sample; what a source does between its readings is not recorded. A power read every few seconds integrates within a fraction of a percent; one read every few minutes misses short loads, and an energy counter with `Delta` is then the better source. Linear interpolation would be wrong for a change-driven series, as it would ramp a value that held for an hour over that hour.

## Store implementation notes

### In-Memory History

- `ConcurrentDictionary<string, PropertyBuffer>` by property path.
- Array-backed ring with a lock per property.
- Lock-free monotonic store-wide eviction watermark.
- Immediate query visibility.
- No persistence across restart.
- Default `MaxAgeSeconds`: `60`.
- Default `MaxPointsPerProperty`: `1_000`.
- Default `BufferTimeMilliseconds`: `250`.
- Default `MaxJsonSize`: `8_192`.
- Metrics include recorded, oversize, evicted, property and sample counts, memory size in bytes, and throughput.

### SQLite History

- One `WITHOUT ROWID` history database per daily, weekly, or monthly partition.
- `(path, ts)` primary key and `INSERT OR REPLACE` retry behavior.
- WAL mode with pooling disabled.
- `moves.db` metadata sidecar for moves and coverage ranges.
- Serialized connection access because `SqliteConnection` and commands are not thread-safe.
- A partition's connection is cached while it is used. The sweep closes one that has not been used for five minutes, which frees all of its memory in SQLite. The partition being written stays open as long as flushes come more often than that. glibc keeps freed heap in its arenas, so after closing any connection, including one retention deletes, the sweep calls `malloc_trim` on Linux with glibc (a no-op elsewhere), which handed about 130 MB back to the operating system in a Linux reproduction. Every connection would otherwise stay open until retention deletes its file, so one query spanning the year kept the page cache of every partition for the life of the process.
- A stopped or disabled store answers queries with no samples and claims no coverage, so other stores answer instead. Stopping waits for a query in progress, then closes every connection, and the engine never opens one again. The sweep that closes idle connections only runs while the store does, so a stopped store that kept reading held every connection a query opened until the process exited.
- A connection opened to a partition whose range has already ended runs with a 256 KiB page cache instead of SQLite's default of 2000 KiB. It bounds the peak a query spanning every partition reaches before the sweep closes them, about 2 MB per partition with the default, and the peak is what the process holds for those five minutes and wherever trimming does not apply. A query reads a past partition mostly once, which the operating system's file cache already serves; repeated year-long chart queries ran at most 3% slower with the smaller cache.
- A held-value look-back stops at the start of the coverage holding its instant; the Delta look-back has no such bound. Resolving the column kind walks every partition for a path none of them holds, which a bucketed query or a Delta look-back does. Such a path is then remembered, up to 4096 paths, until a flush writes it, and later reads of it open no partition. A raw query or held-value look-back does not resolve the column kind before finding rows, so it neither walks for it nor remembers the path.
- Pending and in-flight sample accounting under one lock.
- Starting samples are recorded and flushed in parts of about `10_000`, so that a large graph leaves room for changes below the limit of `100_000` pending samples.
- Flush serialization under a separate gate.
- No lock path acquires the pending lock while already holding the connection lock.
- Default `MaxAgeDays`: `365`.
- Default `FlushIntervalSeconds`: `10`.
- Default `BufferTimeMilliseconds`: `250`.
- Default `PartitionInterval`: `Weekly`.
- Default `MaxJsonSize`: `8_192`.
- Metrics include recorded and oversize counts, queue depth, drop count, storage size in bytes, last successful flush, errors, and throughput.

`InMemory.MaxAge` should remain comfortably larger than a persistent store's flush interval. The defaults provide a recent overlap so the live edge stays available while SQLite commits.

### Configuration summary

| Knob | InMemory | SQLite | TimescaleDB (planned) |
|---|---|---|---|
| `Priority` | 100 | 50 | 10 |
| `MaxAge` (retention) | 60 s | 365 d | 365 d |
| `FlushInterval` | n/a (direct) | 10 s | 5 s |
| `BufferTime` (coalesce) | 250 ms | 250 ms | 250 ms |
| `PartitionInterval` | n/a | Weekly | n/a (1-day chunks) |
| `MaxPointsPerProperty` | 1000 | n/a | n/a |
| `MaxJsonSize` | 8 KB | 8 KB | 8 KB |

## UI and MCP

The history subjects implement `ITitleProvider` and render as "In-Memory History" and "SQLite History".

The property history dialog is available for eligible `[State]` properties when at least one store exists. It supports preset and custom ranges, raw, fixed or calendar (day, week, month in the viewer's time zone) buckets, and type-aware aggregation choices. Numeric properties render as a line chart, split at explicit null gaps, and the `Delta` of a cumulative counter as bars, one per bucket. The `Integral` of a power or another rate with an integral unit is drawn as bars too, also next to the `Delta` of an energy counter. The dialog and the `HistoryChart` widget draw a total (`Count`, `Sum` or `Integral`) bucket that was recorded for less than 99 % of it as a gap rather than as a too-low value (partial buckets: [Query semantics](#query-semantics)). The recorded time is what the series coverage covers, and for `Integral` how long the value was known (`HistoryIntegralPoint.KnownDuration`), so a meter that reported no value for part of a day counts like a gap in recording. A bucket recorded for at least 99 % of it is drawn, never more than 1 % too low, and the tooltip of an `Integral` bar names the recorded share. Hiding any partly recorded bucket would hide nearly every day and month, because a restart leaves a gap of a few seconds. A run with a single point is drawn as a flat segment so it stays visible: one bucket wide for a bucketed query, held until the next point for raw samples, and never past the window end.

### State timeline

A discrete property renders as a state timeline instead: a proportional band of constant-value runs, a legend, and a newest-first table of transitions with durations. Discrete means `bool`, `enum` or `string` by type, or anything marked `[State(IsDiscrete = true)]`, except a `[Historizable]` type, which is never discrete.

The reason is that a line chart misrepresents a discrete value three ways at once: the value axis auto-scales far past a 0/1 range, an averaging default reports fractions for a state that was never fractional, and joining the points implies the value passed through everything in between.

Discrete properties default to the raw period, so transitions keep their exact times rather than being rounded to a bucket edge, and only `Last`, `First` and `Count` are offered. A state band is always queried as raw samples, also in a bucketed chart, because a bucket without a sample cannot tell an unknown value from one recorded as empty; the period applies to lines only. Over a long range a band holds only the newest raw samples up to the point cap, and the span before the oldest of them shows as "No data".

The band distinguishes three states, which is the distinction a line chart cannot draw at all:

| Rendering | Meaning |
|---|---|
| Coloured run | a value was held over this span |
| Neutral run, "(no value)" | the value was recorded as empty (an explicit null) |
| Hatched run, "No data" | the value is unknown: no store covers this span, or no sample was recorded in its coverage session before it |

Filling the start of a window needs the value held entering it, which a raw query does not return, so the merger exposes `GetValueAtAsync`. Without it a property whose last change predates the window renders as unknown rather than as its actual state.

A held value never crosses a coverage gap. The look-back follows coverage that adjoins or overlaps across stores (see [Cross-store merge](#cross-store-merge)), and a value recorded before a gap ends at the gap, so the band shows "No data" from the gap until the next sample. After a restart the band continues from the [starting sample](#starting-samples).

A `[Historizable]` value that is neither a number nor a state, such as a `GeoCoordinate`, opens on raw samples and renders as a newest-first table. For raw samples the oldest row is the value held at the start of the range, so a value that did not change in it still shows, unless the range holds more samples than the point cap and the result is truncated. An object shows its members as `name value` pairs, a recorded null shows as "no value", and an oversize value as "(value too large)". The `HistoryChart` widget shows such a property as "not chartable".

`get_property_history` takes:

| Parameter | Required | Default | Notes |
|---|---|---|---|
| `paths` | yes | | one or more canonical property paths |
| `from` | yes | | ISO 8601; without an offset it is local time in `time_zone`, an explicit `Z` or offset is honored |
| `to` | no | now | ISO 8601, read like `from` |
| `bucket` | no | null (raw) | a fixed size such as `5m`, `30s`, `1h`, `7d` (epoch-aligned), or `day`, `week`, `month`, `year` (local periods in `time_zone`; weeks start Monday) |
| `time_zone` | no | server local zone | IANA id such as `Europe/Zurich`, for every query; blank counts as absent |
| `aggregation` | no | `Last` | case-insensitive match against `HistoryAggregations`; `Delta` needs a bucket (else the call returns "Delta needs a bucket.") and only serves properties whose State attribute has `IsCumulative`, otherwise that path carries an error; a path that does not resolve to a readable property carries `Path not found: <path>` for every aggregation, and one whose property the access policy does not allow history on carries `History is not available: ...` |
| `max_points` | no | 10000 raw, 1000 bucketed | maximum points per path; can only lower the default |
| `coverage` | no | `summary` | `summary` or `ranges`; `ranges` also lists the covered ranges |

The response carries the resolved `from` and `to`, the `time_zone`, one coverage summary and a per-path `series` map:

- `coverage`: the covered fraction of the range (`ratio`, rounded toward zero so a range with a gap never reads as 1), the number of `gaps` and the `largest_gap` as a compact duration such as `2h14m`. With `coverage: "ranges"` it also lists the covered `ranges` as `[from, to]` pairs. The summary and the ranges describe `[from, to)`. For a bucketed query, `partial` lists the buckets of the returned grid that the series coverage covers only partly (partial buckets: [Query semantics](#query-semantics)), including an oldest bucket that lacks coverage before `from`, in the form of the points' first element (a calendar label or a full timestamp); their `Count`, `Sum` and `Integral` are lower bounds over the covered part. `partial` is omitted when empty and for raw queries. The whole `coverage` object is that of the first served series; a series whose coverage differs, for example because the point limit truncated it, carries its own `ranges` when ranges are requested.
- per path: a value type hint (number / string / boolean / enum, or object for a `[Historizable]` type whose points are JSON values, and null when history does not record the property), the `unit` when the property's State attribute has one other than `Default` (the `StateUnit` name, for example `WattHour`), points as `[timestamp, value]` pairs, where a null value means no coverage or no known value. The point limit keeps the newest points and drops the oldest: a cut series carries `truncated: true` and `complete_from`, the full timestamp of its first returned point, from which the series is complete (for calendar buckets too, not a label). A caller narrows `from` and `to` or uses a coarser bucket to see older data. `Delta` returns the counter's own unit, so a `WattHour` counter yields Wh per bucket. `Integral` returns the hour-based unit, so a `Watt` property yields `WattHour`, and its series lists in its own `partial` the buckets whose value was known for only part of them, unrecorded or recorded as null, as `[bucket, known share]` pairs with the share floored to four decimals. Values an aggregation computes (`SampleAverage`, `TimeWeightedAverage`, `Sum`, `StandardDeviation`, `Delta` and `Integral`) are rounded to 12 significant digits (`500.18000000000757` becomes `500.18`); raw samples and the aggregations that return a recorded sample (`Last`, `First`, `Minimum`, `Maximum`) and `Count` are returned as recorded.

When no path could be served, `coverage` is omitted.

One zone governs the whole call: it reads `from` and `to` when they carry no offset, aligns calendar buckets and formats every timestamp in the response. A local time the clocks skip resolves to the instant after the gap, and one that occurs twice to the earlier instant. The response always names the zone in `time_zone`; the default is the server's local zone, reported by its IANA id. Every timestamp (`from`, `to`, raw and fixed-bucket points, coverage ranges) is local time in the zone with its offset, for example `2026-01-01T00:00:00+01:00`, or `Z` when the offset is zero, with fractional seconds only when they are not zero. Offsets change with daylight saving, so a client compares instants, not strings. Raw samples show no gaps, so an agent reading a raw state timeline with a `ratio` below 1 should request the ranges.

Calendar bucket points carry their period in the zone instead of a timestamp: `2026-03-29` for a day, the ISO 8601 week `2026-W13` (numbered in its ISO week-numbering year), `2026-03` for a month and `2026` for a year. Days are 23 or 25 hours long across daylight saving changes; a skipped local midnight starts the day at the transition.

Unknown or non-servable aggregations return a structured error with the `available` set; empty results are not errors, but a path that does not resolve to a readable property returns a per-path `Path not found: <path>` error for every aggregation, and one whose property the access policy does not allow history on returns a per-path `History is not available: ...` error. `Delta` and `Integral` without a bucket are refused, because raw samples would read as increases or energy. Aggregation input is normalized case-insensitively at the MCP boundary. Internal identifiers use ordinal comparison.

## Planned TimescaleDB tier

The planned store uses Npgsql binary `COPY`, a hypertable with daily chunks, `drop_chunks` retention, idempotent schema bootstrap, and an async gate for connection and reconnect state.

It must use the same coverage contract:

- a small durable coverage-range table;
- a new session range after restart or loss of continuity;
- a heartbeat advanced only after accepted writes are durable;
- no gap for an outage whose complete bounded backlog is later committed;
- a gap after any dropped sample;
- retention pruning of both chunks and coverage metadata.

Queries should send the relevant range predicate to PostgreSQL rather than loading coverage rows per property. A toolkit time-weighted-average path is only valid when it preserves explicit null boundaries and matches the portable parity suite.

## Known limitations and roadmap

- `[Historizable]` values are serialized with reflection-based System.Text.Json, which Native AOT does not support yet (#516).
- Changing a property's declared type changes its storage column. Older samples under another type may not be visible.
- Turning off `IsHistorized`, or removing `[State]`, for a property that has history keeps its stored samples, and a query of that path carries the last recorded value forward through later covered ranges as if it were still current.
- Service cancellation or a hard crash can lose changes still in the coalescing queue. A hard crash can also lose samples accepted by the engine since the last durable flush. These losses cannot retroactively mark their exact tail as a coverage gap.
- The in-memory store loses all data on restart.
- Move detection cannot discover moves that occurred while HomeBlaze was stopped.
- Per-property time resolution is bounded by the change queue's coalescing interval.
- When the requested bucket size exceeds `InMemory.MaxAge`, no store covers the whole newest bucket, so it is served partially, usually by the persistent store, whose coverage covers the bucket start but ends at its last flush. It omits the samples outside that store's coverage, so its `Count` and `Sum` are lower bounds. Raise `MaxAgeSeconds` for a complete live edge.
- A held value is unknown at the live edge when the coverage of the stores does not meet there, such as when the persistent store's flush interval exceeds `InMemory.MaxAge`: a value that has not changed since then is null until the persistent store flushes past it.
- A value without a [starting sample](#starting-samples) is unknown until it next changes. The coverage range that starts after a pending queue overflow has no starting samples either.
- A move has the time of the change that reveals it. After a collection is reordered without a new attach, a first change whose source measured it before recording started therefore dates the move too early, and the property shows values that another subject recorded at that path.
- Subject-bearing state, full graph snapshots, `Rate`, `StateDuration`, interpolation, compression, and continuous aggregates are future work.

The planned snapshot layer stores periodic compressed whole-graph snapshots and reconstructs a requested time by finding the nearest prior snapshot and replaying scalar, structural, and move events. Planned MCP tools are `get_snapshot` and capped `get_snapshots`.

## Design decisions

| Decision | Reason |
|---|---|
| Independent store subjects | Matches HomeBlaze connector configuration and avoids a central lifecycle owner |
| Store-wide coverage ranges | Makes completeness explicit while keeping metadata and routing bounded |
| Immutable coverage snapshots | Prevents torn reads and avoids allocations during merger planning |
| Persisted SQLite health ranges | Preserves restart and drop gaps without scanning years of samples |
| Per-bucket single-owner dispatch | Prevents mathematically invalid aggregate merging |
| Cross-store carry with gap reset | Keeps sparse state correct without inventing values through outages |
| Typed value columns | Preserves integer precision and enables native numeric aggregation |
| Streaming SQLite TWA | Keeps long queries bounded in memory and avoids `ATTACH` limits |
| Bounded pending persistence queue | Protects 24/7 hosts from unbounded memory growth during outages |
| Engine and subject split | Keeps storage logic graph-free, testable, and extraction-ready |
