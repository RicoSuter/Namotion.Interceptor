namespace HomeBlaze.Energy.Site.Reading;

/// <summary>
/// A configured value that is not known now.
/// </summary>
/// <param name="Entry">The entry of the configuration, such as "Grid meter 1".</param>
/// <param name="Path">The configured path.</param>
/// <param name="Problem">What is wrong, as the end of a sentence that begins with the entry. It stays the same while the value is missing.</param>
internal sealed record MissingInput(string Entry, string Path, string Problem)
{
    /// <summary>
    /// Whether the value has already been silent for some minutes, so that there is nothing left to wait for.
    /// </summary>
    public bool IsTimedOut { get; init; }

    /// <summary>
    /// A sentence for the user.
    /// </summary>
    public string Message => $"{Entry} ('{Path}') {Problem}.";
}
