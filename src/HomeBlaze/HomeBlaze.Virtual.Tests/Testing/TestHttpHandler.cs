using System.Collections.Concurrent;
using System.Net;

namespace HomeBlaze.Virtual.Tests.Testing;

/// <summary>Answers requests by their URL and counts them. A URL without an answer is not found.</summary>
internal sealed class TestHttpHandler : HttpMessageHandler
{
    private readonly ConcurrentDictionary<string, Func<CancellationToken, Task<HttpResponseMessage>>> _answers = new();
    private readonly ConcurrentDictionary<string, int> _requestCounts = new();

    /// <summary>The number of requests for the URL so far.</summary>
    public int GetRequestCount(string url) => _requestCounts.GetValueOrDefault(url);

    /// <summary>Answers further requests for the URL with the text.</summary>
    public void Answer(string url, string content, HttpStatusCode statusCode = HttpStatusCode.OK) =>
        Answer(url, () => new HttpResponseMessage(statusCode) { Content = new StringContent(content) });

    /// <summary>Answers further requests for the URL with what the function returns or throws.</summary>
    public void Answer(string url, Func<HttpResponseMessage> answer) =>
        _answers[url] = _ => Task.FromResult(answer());

    /// <summary>
    /// Holds back the answer to further requests for the URL until the returned source completes. A held request ends when
    /// it is canceled, unless <paramref name="ignoreCancellation"/> is set, as for an answer that was already on its way.
    /// </summary>
    public TaskCompletionSource<HttpResponseMessage> Hold(string url, bool ignoreCancellation = false)
    {
        var answer = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        _answers[url] = cancellationToken => ignoreCancellation ? answer.Task : answer.Task.WaitAsync(cancellationToken);
        return answer;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        // The answer is chosen before the request counts, so that a test that waits for the count can set the next one.
        var url = request.RequestUri!.OriginalString;
        var answer = _answers.GetValueOrDefault(url);
        _requestCounts.AddOrUpdate(url, 1, (_, count) => count + 1);
        return answer is null ? new HttpResponseMessage(HttpStatusCode.NotFound) : await answer(cancellationToken);
    }
}
