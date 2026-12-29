using HomeBlaze.History.Abstractions;

namespace HomeBlaze.History.Sqlite;

/// <summary>
/// A path's integer id in one partition file and the column kind its <c>paths</c> row stores.
/// </summary>
internal readonly record struct InternedPath(long Id, ValueColumn Column, bool IsUlong);
