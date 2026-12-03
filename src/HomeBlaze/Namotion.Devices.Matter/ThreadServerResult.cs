namespace Namotion.Devices.Matter;

/// <summary>What became of the part of a check that needs the Matter server.</summary>
/// <param name="IsDone">Whether it was done without a problem. Without one, false means that the connection is missing or was lost.</param>
/// <param name="Problem">The problem in plain words, or null.</param>
internal readonly record struct ThreadServerResult(bool IsDone, string? Problem)
{
    /// <summary>It was done.</summary>
    public static readonly ThreadServerResult Done = new(true, null);

    /// <summary>There is no connection, which the controller shows itself; the next one requests another check.</summary>
    public static readonly ThreadServerResult NotConnected = new(false, null);

    /// <summary>It failed.</summary>
    public static ThreadServerResult Failed(string problem) => new(false, problem);
}
