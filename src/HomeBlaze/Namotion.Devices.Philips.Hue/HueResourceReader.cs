using System.Net;
using System.Runtime.InteropServices;
using System.Text.Json;
using HueApi.Models;

namespace Namotion.Devices.Philips.Hue;

/// <summary>
/// Reads all resources of one type from the bridge. An item whose JSON is unchanged since the previous read returns
/// the instance deserialized then, so that it is neither deserialized nor written to the model again.
/// </summary>
/// <remarks>
/// The returned resources are shared with later reads: callers must not change them. Not thread-safe: one poll at a time.
/// </remarks>
internal sealed class HueResourceReader<T> where T : HueResource
{
    // The options the SDK reads its responses with.
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);

    private readonly string _path;
    private readonly string _resourceName;

    private Dictionary<Guid, Entry> _entries = [];
    private Dictionary<Guid, Entry> _nextEntries = [];

    public HueResourceReader(string resourceName)
    {
        _resourceName = resourceName;
        _path = "clip/v2/resource/" + resourceName;
    }

    /// <summary>
    /// Reads the resources, or throws when the bridge answered with errors and no data, or with a failure status.
    /// </summary>
    public async Task<T[]> ReadAsync(HttpClient httpClient, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        // The body is parsed from the connection into pooled buffers instead of an array of its size. The timeout of
        // the HttpClient then covers only the headers, so it is applied to the body here.
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(httpClient.Timeout);
        using var response = await httpClient
            .GetAsync(_path, HttpCompletionOption.ResponseHeadersRead, timeout.Token)
            .ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.Forbidden)
        {
            throw new UnauthorizedAccessException();
        }

        await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: timeout.Token).ConfigureAwait(false);

        var root = document.RootElement;
        var data = root.ValueKind == JsonValueKind.Object &&
                   root.TryGetProperty("data", out var dataElement) &&
                   dataElement.ValueKind == JsonValueKind.Array
            ? dataElement
            : default;

        var count = data.ValueKind == JsonValueKind.Array ? data.GetArrayLength() : 0;
        if (count == 0)
        {
            ThrowOnErrors(root);
        }

        response.EnsureSuccessStatusCode();
        return Read(data, count);
    }

    private T[] Read(JsonElement data, int count)
    {
        _nextEntries.Clear();
        var resources = new T[count];
        if (count > 0)
        {
            var index = 0;
            foreach (var item in data.EnumerateArray())
            {
                resources[index++] = Read(item);
            }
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
            return item.Deserialize<T>(SerializerOptions)!;
        }

        var json = JsonMarshal.GetRawUtf8Value(item);
        if (!_entries.TryGetValue(id, out var entry) || !json.SequenceEqual(entry.Json))
        {
            entry = new Entry(json.ToArray(), item.Deserialize<T>(SerializerOptions)!);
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
