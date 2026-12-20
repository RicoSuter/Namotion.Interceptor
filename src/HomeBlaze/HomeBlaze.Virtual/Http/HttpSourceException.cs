namespace HomeBlaze.Virtual.Http;

/// <summary>A source gave no JSON. The message is for the user and does not contain the URL of the source.</summary>
internal sealed class HttpSourceException(string message, Exception? innerException = null, bool isUnexpected = false)
    : IOException(message, innerException)
{
    /// <summary>
    /// Whether the read failed in a way the reader does not know, such as by a fault; the inner exception is then the one
    /// that was thrown, whose message can contain the URL.
    /// </summary>
    public bool IsUnexpected { get; } = isUnexpected;

    /// <summary>Creates the exception of a read that failed unexpectedly, which names only the type of the exception.</summary>
    public static HttpSourceException Unexpected(Exception exception) =>
        new($"The read failed unexpectedly ({exception.GetType().Name}).", exception, isUnexpected: true);
}
