using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Devices.UniFi.Client;
using Namotion.Devices.UniFi.Model;

namespace Namotion.Devices.UniFi.Tests.Testing;

internal static class Fixtures
{
    internal static string Read(string name) => File.ReadAllText(GetPath(name));

    /// <summary>Resolves a role (gateway, switch, accessPoint, defaultNetwork, iotNetwork, guestNetwork, siteId) to its anonymized id from fixture-index.json.</summary>
    internal static Guid GetId(string role) => Guid.Parse(JsonNode.Parse(Read("fixture-index.json"))![role]!.GetValue<string>());

    /// <summary>Creates a handler that serves the recorded fixtures by request path and query. Nothing leaves the process.</summary>
    /// <param name="maxPageSize">Caps the page size of list responses below the requested limit.</param>
    internal static FixtureHandler CreateHandler(int? maxPageSize = null) => new() { MaxPageSize = maxPageSize };

    internal static UniFiConnection CreateConnection(HttpMessageHandler handler) =>
        new(handler, "unifi.test", "test-key", NullLogger.Instance);

    /// <summary>Polls the fixture site through <paramref name="handler"/>.</summary>
    internal static async Task<UniFiSnapshot> PollAsync(FixtureHandler handler)
    {
        using var connection = CreateConnection(handler);
        return await UniFiPoller.PollAsync(connection, GetId("siteId"), CancellationToken.None);
    }

    private static string GetPath(string name) => Path.Combine(AppContext.BaseDirectory, "Fixtures", name);
}

internal sealed record RecordedRequest(HttpMethod Method, string Path, string Query);

/// <summary>
/// Serves fixtures: /v1/info, /v1/sites, the site lists (clients, devices, networks, wifi/broadcasts, firewall/zones, paged by offset and limit)
/// and the details /devices/{id}, /devices/{id}/statistics/latest and /networks/{id}. Everything else answers 404.
/// </summary>
internal sealed class FixtureHandler : HttpMessageHandler
{
    private readonly ConcurrentQueue<RecordedRequest> _requests = new();
    private readonly ConcurrentDictionary<string, (HttpStatusCode StatusCode, string Body)> _overrides = new();
    private readonly ConcurrentDictionary<string, Exception> _failures = new();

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

    /// <summary>Serves <paramref name="path"/> from the fixtures again.</summary>
    internal void Reset(string path)
    {
        _overrides.TryRemove(path, out _);
        _failures.TryRemove(path, out _);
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

    private static HttpResponseMessage Json(HttpStatusCode statusCode, string body) => new(statusCode)
    {
        Content = new StringContent(body, Encoding.UTF8, "application/json")
    };
}
