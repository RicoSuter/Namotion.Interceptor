namespace HomeBlaze.Energy.Loads;

/// <summary>
/// What a <see cref="ISteeredLoad"/> must know to give its device back as it was before it was steered. It belongs to the serial
/// number of that device, and to its place only when it reports none. While another device is there, nothing is sent because of it.
/// </summary>
/// <param name="Data">What only the load itself can read. Save it as it is.</param>
internal sealed record LoadChanges(string Data)
{
    /// <summary>
    /// The device is not steered, and nothing is left to undo.
    /// </summary>
    public static LoadChanges None { get; } = new(string.Empty);
}
