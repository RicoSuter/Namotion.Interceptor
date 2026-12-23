using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Namotion.Devices.UniFi.Client;

namespace Namotion.Devices.UniFi.Tests.Testing;

/// <summary>
/// Serves fixtures: /v1/info, /v1/sites, the site lists (clients, devices, networks, wifi/broadcasts, firewall/zones, paged by offset and limit),
/// the details /devices/{id}, /devices/{id}/statistics/latest and /networks/{id}, and the internal stat/device and stat/sta of any site.
/// Everything else answers 404. A path below /v1 is given without the part up to /v1, any other path in full.
/// </summary>
internal sealed class FixtureHandler : HttpMessageHandler
{
    private readonly ConcurrentQueue<RecordedRequest> _requests = new();
    private readonly ConcurrentDictionary<string, (HttpStatusCode StatusCode, string Body)> _overrides = new();
    private readonly ConcurrentDictionary<string, Exception> _failures = new();
    private readonly ConcurrentDictionary<string, TaskCompletionSource> _holds = new();
    private readonly ConcurrentDictionary<string, Func<HttpContent>> _bodies = new();

    internal int? MaxPageSize { get; init; }

    internal IReadOnlyList<RecordedRequest> Requests => _requests.ToArray();

    /// <summary>Answers requests to <paramref name="path"/> (below /v1, for example /sites) with a fixed status code and body instead of the fixture.</summary>
    internal FixtureHandler Override(string path, HttpStatusCode statusCode, string body = "")
    {
        _overrides[path] = (statusCode, body);
        return this;
    }

    /// <summary>Fails requests to <paramref name="path"/> (below /v1) with the exception, as a transport failure does.</summary>
    internal FixtureHandler Fail(string path, Exception exception)
    {
        _failures[path] = exception;
        return this;
    }

    /// <summary>Holds requests to <paramref name="path"/> until they are canceled.</summary>
    /// <returns>A task that completes when a request to the path arrives.</returns>
    internal Task Hold(string path)
    {
        var arrived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _holds[path] = arrived;
        return arrived.Task;
    }

    /// <summary>Answers requests to <paramref name="path"/> with the headers of a success and a body that never arrives, until the request is canceled.</summary>
    internal FixtureHandler StallBody(string path)
    {
        _bodies[path] = static () => new StalledContent();
        return this;
    }

    /// <summary>Answers requests to <paramref name="path"/> with the fixture file <paramref name="fixture"/> as a body that fails when it is buffered.</summary>
    internal FixtureHandler StreamOnlyBody(string path, string fixture)
    {
        var body = Fixtures.Read(fixture);
        _bodies[path] = () => new StreamOnlyContent(body);
        return this;
    }

    /// <summary>Answers requests to <paramref name="path"/> with a success whose body is one byte larger than <see cref="GetOnlyHandler.MaxBodySize"/>.</summary>
    /// <param name="path">The path, as for <see cref="Override"/>.</param>
    /// <param name="isLengthKnown">Whether the response states the length of the body.</param>
    internal FixtureHandler OversizeBody(string path, bool isLengthKnown)
    {
        _bodies[path] = () => new OversizedContent(isLengthKnown);
        return this;
    }

    /// <summary>Serves <paramref name="path"/> from the fixtures again.</summary>
    internal void Reset(string path)
    {
        _overrides.TryRemove(path, out _);
        _failures.TryRemove(path, out _);
        _holds.TryRemove(path, out _);
        _bodies.TryRemove(path, out _);
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var uri = request.RequestUri!;
        _requests.Enqueue(new RecordedRequest(request.Method, uri.AbsolutePath, uri.Query));

        var index = uri.AbsolutePath.IndexOf("/v1", StringComparison.Ordinal);
        var path = index < 0 ? uri.AbsolutePath : uri.AbsolutePath[(index + 3)..];

        if (_failures.TryGetValue(path, out var failure))
        {
            return Task.FromException<HttpResponseMessage>(failure);
        }

        if (_holds.TryGetValue(path, out var arrived))
        {
            arrived.TrySetResult();
            return HoldAsync(cancellationToken);
        }

        if (_bodies.TryGetValue(path, out var createBody))
        {
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = createBody() });
        }

        if (_overrides.TryGetValue(path, out var overridden))
        {
            return Task.FromResult(Json(overridden.StatusCode, overridden.Body));
        }

        return Task.FromResult(Serve(path, uri.Query));
    }

    private HttpResponseMessage Serve(string path, string query)
    {
        var segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var (fixture, paged) = segments switch
        {
            ["info"] => ("info.json", false),
            ["sites"] => ("sites.json", true),
            ["sites", _, "clients"] => ("clients.json", true),
            ["sites", _, "devices"] => ("devices.json", true),
            ["sites", _, "networks"] => ("networks.json", true),
            ["sites", _, "wifi", "broadcasts"] => ("wifi-broadcasts.json", true),
            ["sites", _, "firewall", "zones"] => ("firewall-zones.json", true),
            ["sites", _, "devices", var deviceId] => ($"device-{deviceId}.json", false),
            ["sites", _, "devices", var deviceId, "statistics", "latest"] => ($"device-statistics-{deviceId}.json", false),
            ["sites", _, "networks", var networkId] => ($"network-{networkId}.json", false),
            ["proxy", "network", "api", "s", _, "stat", "device"] => ("stat-device.json", false),
            ["proxy", "network", "api", "s", _, "stat", "sta"] => ("stat-sta.json", false),
            _ => (null, false)
        };

        var file = fixture is null ? null : Path.Combine(AppContext.BaseDirectory, "Fixtures", fixture);
        if (file is null || !File.Exists(file))
        {
            return Json(HttpStatusCode.NotFound, """{"statusCode":404,"code":"api.not-found","message":"Not found"}""");
        }

        var content = File.ReadAllText(file);
        return Json(HttpStatusCode.OK, paged ? Page(content, query) : content);
    }

    private string Page(string content, string query)
    {
        var parameters = System.Web.HttpUtility.ParseQueryString(query);
        var offset = int.TryParse(parameters["offset"], out var parsedOffset) ? parsedOffset : 0;
        var limit = int.TryParse(parameters["limit"], out var parsedLimit) ? parsedLimit : 25;
        if (MaxPageSize is { } maxPageSize)
        {
            limit = Math.Min(limit, maxPageSize);
        }

        var page = JsonNode.Parse(content)!.AsObject();
        var data = page["data"]!.AsArray();
        var slice = new JsonArray(data.Skip(offset).Take(limit).Select(item => item!.DeepClone()).ToArray());
        page["offset"] = offset;
        page["limit"] = limit;
        page["count"] = slice.Count;
        page["totalCount"] = data.Count;
        page["data"] = slice;
        return page.ToJsonString();
    }

    private static async Task<HttpResponseMessage> HoldAsync(CancellationToken cancellationToken)
    {
        await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        throw new InvalidOperationException("A held request ends only by cancellation.");
    }

    private static HttpResponseMessage Json(HttpStatusCode statusCode, string body) => new(statusCode)
    {
        Content = new StringContent(body, Encoding.UTF8, "application/json")
    };
}
