namespace HomeBlaze.Authentication.Internal;

/// <summary>The outcome of <see cref="AdminSeeding.SeedAsync"/>.</summary>
internal enum SeedOutcome
{
    /// <summary>No person and no seed marker existed: the administrator was seeded and the marker written.</summary>
    Seeded,

    /// <summary>A person existed, so no administrator was seeded.</summary>
    AlreadyHasUsers,

    /// <summary>The seed marker existed but no person did: nothing was seeded and the database is marked unavailable.</summary>
    MarkerWithoutUsers,

    /// <summary>The database was unavailable, so nothing was done.</summary>
    DatabaseUnavailable
}
