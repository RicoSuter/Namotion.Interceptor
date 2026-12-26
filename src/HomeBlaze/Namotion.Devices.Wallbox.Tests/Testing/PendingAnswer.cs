namespace Namotion.Devices.Wallbox.Tests.Testing;

/// <summary>
/// An answer of the cloud that a test gives once the request has arrived.
/// </summary>
internal sealed class PendingAnswer
{
    private readonly TaskCompletionSource _requested = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource<string> _answer = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>
    /// Completes once the first request has arrived.
    /// </summary>
    public Task Requested => _requested.Task;

    /// <summary>
    /// Receives a request.
    /// </summary>
    public Task<string> RequestAsync()
    {
        _requested.TrySetResult();
        return _answer.Task;
    }

    /// <summary>
    /// Answers every request received so far and later ones.
    /// </summary>
    public void Set(string body) => _answer.SetResult(body);

    /// <summary>
    /// Fails every request received so far and later ones.
    /// </summary>
    public void Fail(Exception exception) => _answer.SetException(exception);
}
