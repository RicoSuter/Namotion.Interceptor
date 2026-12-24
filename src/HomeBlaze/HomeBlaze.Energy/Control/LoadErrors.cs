namespace HomeBlaze.Energy.Control;

/// <summary>
/// Remembers which load has broken its contract with an exception, so that the user sees its name.
/// </summary>
internal static class LoadErrors
{
    private const string LoadNameKey = "HomeBlaze.Energy.LoadName";

    /// <summary>
    /// Finds the name of the load that has thrown an exception, or null.
    /// </summary>
    public static string? FindLoadName(Exception exception) => exception.Data[LoadNameKey] as string;

    /// <summary>
    /// Runs something that uses a load.
    /// </summary>
    public static T Run<T>(string loadName, Func<T> function)
    {
        try
        {
            return function();
        }
        catch (Exception exception)
        {
            exception.Data[LoadNameKey] = loadName;
            throw;
        }
    }
}
