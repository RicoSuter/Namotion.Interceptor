using System.Net;
using System.Runtime.InteropServices;
using System.Text.Json;
using HueApi.Models;

namespace Namotion.Devices.Philips.Hue;

/// <summary>
/// Reads all resources of one type from the bridge. An item whose JSON is unchanged since the previous read returns
/// the instance deserialized then, so that it is not deserialized again and writing it again is no change.
/// </summary>
/// <remarks>
/// The returned resources are shared with later reads: callers must not change them. Not thread-safe: one poll at a time.
/// </remarks>
internal sealed class HueResourceReader<T> where T : HueResource
{
    private readonly string _path;
    private readonly string _resourceName;
    private readonly TimeProvider _timeProvider;

    private Dictionary<Guid, Entry> _entries = [];
    private Dictionary<Guid, Entry> _nextEntries = [];

    public HueResourceReader(string resourceName, TimeProvider timeProvider)
    {
        _resourceName = resourceName;
        _path = "clip/v2/resource/" + resourceName;
        _timeProvider = timeProvider;
    }

    /// <summary>
    /// Reads the resources.
    /// </summary>
    /// <exception cref="UnauthorizedAccessException">The bridge refuses the application key.</exception>
    /// <exception cref="InvalidOperationException">The bridge answers with errors and no data, or without a data list.</exception>
    /// <exception cref="HttpRequestException">The bridge answers with a failure status and no errors.</exception>
    /// <exception cref="JsonException">
    /// The body is not valid JSON or an item is not a valid resource. The resources of the previous read stay cached.
    /// </exception>
    /// <exception cref="TimeoutException">
    /// The body does not arrive within the timeout of the <paramref name="httpClient"/>, counted from the request. A
    /// timeout before the headers arrive is thrown by the <paramref name="httpClient"/> itself.
    /// </exception>
    public async Task<T[]> ReadAsync(HttpClient httpClient, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        // The body is parsed from the connection into pooled buffers instead of an array of its size, so the timeout
        // of the HttpClient covers only the headers. This deadline, started with the request, also bounds the body.
        using var deadline = new CancellationTokenSource(httpClient.Timeout, _timeProvider);
        using var deadlineSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, deadline.Token);

        using var response = await httpClient
            .GetAsync(_path, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.Forbidden)
        {
            throw new UnauthorizedAccessException();
        }

        // The rate limiter answers with an HTML page, which would only fail as invalid JSON.
        if (!response.IsSuccessStatusCode && response.Content.Headers.ContentType?.MediaType != "application/json")
        {
            response.EnsureSuccessStatusCode();
        }

        using var document = await ParseAsync(response, httpClient.Timeout, deadlineSource.Token, cancellationToken)
            .ConfigureAwait(false);

        var root = document.RootElement;
        var data = root.ValueKind == JsonValueKind.Object &&
                   root.TryGetProperty("data", out var dataElement) &&
                   dataElement.ValueKind == JsonValueKind.Array
            ? dataElement
            : default;

        var count = data.ValueKind == JsonValueKind.Array ? data.GetArrayLength() : 0;
        if (count == 0 || !response.IsSuccessStatusCode)
        {
            ThrowOnErrors(root);
        }

        response.EnsureSuccessStatusCode();
        if (data.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidOperationException($"The Hue bridge answered without a list of {_resourceName}.");
        }

        return Read(data, count);
    }

    private async Task<JsonDocument> ParseAsync(
        HttpResponseMessage response, TimeSpan timeout, CancellationToken deadline, CancellationToken cancellationToken)
    {
        try
        {
            await using var stream = await response.Content.ReadAsStreamAsync(deadline).ConfigureAwait(false);
            return await JsonDocument.ParseAsync(stream, cancellationToken: deadline).ConfigureAwait(false);
        }
        catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException(
                $"The Hue bridge did not send the {_resourceName} within the HttpClient.Timeout of {timeout.TotalSeconds} seconds.",
                exception);
        }
    }

    private T[] Read(JsonElement data, int count)
    {
        _nextEntries.Clear();
        var resources = new T[count];
        var index = 0;
        foreach (var item in data.EnumerateArray())
        {
            resources[index++] = Read(item);
        }

        // Keeps only the items of this read, so that a removed item is released.
        (_entries, _nextEntries) = (_nextEntries, _entries);
        _nextEntries.Clear();
        return resources;
    }

    private T Read(JsonElement item)
    {
        if (!item.TryGetProperty("id", out var idElement) || !idElement.TryGetGuid(out var id))
        {
            return item.Deserialize<T>(JsonSerializerOptions.Web)!;
        }

        var json = JsonMarshal.GetRawUtf8Value(item);
        if (!_entries.TryGetValue(id, out var entry) || !json.SequenceEqual(entry.Json))
        {
            entry = new Entry(json.ToArray(), item.Deserialize<T>(JsonSerializerOptions.Web)!);
        }

        _nextEntries[id] = entry;
        return entry.Resource;
    }

    private void ThrowOnErrors(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object ||
            !root.TryGetProperty("errors", out var errors) ||
            errors.ValueKind != JsonValueKind.Array ||
            errors.GetArrayLength() == 0)
        {
            return;
        }

        var descriptions = errors.EnumerateArray()
            .Select(error => error.ValueKind == JsonValueKind.Object && error.TryGetProperty("description", out var description)
                ? description.GetString()
                : null);

        throw new InvalidOperationException(
            $"The Hue bridge returned errors instead of {_resourceName}: " + string.Join("; ", descriptions));
    }

    private sealed record Entry(byte[] Json, T Resource);
}
