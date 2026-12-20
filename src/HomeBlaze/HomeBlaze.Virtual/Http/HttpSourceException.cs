namespace HomeBlaze.Virtual.Http;

/// <summary>A source gave no JSON. The message is for the user and does not contain the URL of the source.</summary>
internal sealed class HttpSourceException(string message, Exception? innerException = null) : IOException(message, innerException);
