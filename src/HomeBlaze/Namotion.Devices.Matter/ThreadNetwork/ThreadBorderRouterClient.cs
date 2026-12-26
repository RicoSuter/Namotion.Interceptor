using System.Globalization;
using System.Net;
using System.Text.Json;

namespace Namotion.Devices.Matter.ThreadNetwork;

/// <summary>
/// The REST API of an OpenThread Border Router. Every failure is a <see cref="ThreadBorderRouterException"/>.
/// </summary>
internal sealed class ThreadBorderRouterClient(Uri url, TimeProvider timeProvider) : IDisposable
{
    private const string ActiveDatasetPath = "node/dataset/active";
    private const string StatePath = "node/state";
    private const string FirmwarePath = "node/coprocessor/version";
    private const string Json = "application/json";

    private readonly ThreadBorderRouterConnection _connection = new(url, timeProvider);

    /// <summary>Gets the border router's state in its network.</summary>
    public async Task<ThreadBorderRouterState> GetStateAsync(CancellationToken cancellationToken)
    {
        var (status, body) = await GetAsync(StatePath, Json, cancellationToken).ConfigureAwait(false);
        ThrowUnless(status == HttpStatusCode.OK, HttpMethod.Get, StatePath, status);
        var state = ReadText(StatePath, body);
        return state switch
        {
            "disabled" => ThreadBorderRouterState.Disabled,
            "detached" => ThreadBorderRouterState.Detached,
            "child" => ThreadBorderRouterState.Child,
            "router" => ThreadBorderRouterState.Router,
            "leader" => ThreadBorderRouterState.Leader,
            _ => throw new ThreadBorderRouterException(IsStateName(state)
                ? $"The Thread border router reports an unknown state '{state}'."
                : $"The Thread border router's answer to /{StatePath} is not valid.")
        };
    }

    /// <summary>Gets the version of the stick's firmware, or null when the border router does not report it.</summary>
    public async Task<string?> GetFirmwareAsync(CancellationToken cancellationToken)
    {
        var (status, body) = await GetAsync(FirmwarePath, Json, cancellationToken).ConfigureAwait(false);
        if (status == HttpStatusCode.NotFound)
        {
            return null;
        }

        ThrowUnless(status == HttpStatusCode.OK, HttpMethod.Get, FirmwarePath, status);
        return ReadText(FirmwarePath, body);
    }

    /// <summary>Gets the dataset of the border router's network, or null when it has none.</summary>
    public async Task<ThreadDataset?> GetActiveDatasetAsync(CancellationToken cancellationToken)
    {
        var (status, body) = await GetAsync(ActiveDatasetPath, "text/plain", cancellationToken).ConfigureAwait(false);
        if (status == HttpStatusCode.NoContent)
        {
            return null;
        }

        ThrowUnless(status == HttpStatusCode.OK, HttpMethod.Get, ActiveDatasetPath, status);
        return ThreadDataset.TryParse(body.Trim()) ?? throw CreateInvalidAnswerException(ActiveDatasetPath);
    }

    /// <summary>
    /// Creates a network unless there is one: the border router checks that and writes the dataset in one step. It
    /// fills in every value that is not given, including the keys.
    /// </summary>
    /// <returns>Whether it was created; false when there is a network already or Thread is turned on.</returns>
    public async Task<bool> TryCreateNetworkAsync(string networkName, ushort panId, int channel, CancellationToken cancellationToken)
    {
        var json = string.Create(CultureInfo.InvariantCulture,
            $$"""{"networkName":"{{networkName}}","panId":{{panId}},"channel":{{channel}}}""");
        var (status, _) = await _connection.SendAsync(HttpMethod.Put, ActiveDatasetPath, Json, json, onlyIfAbsent: true, cancellationToken)
            .ConfigureAwait(false);
        if (status is HttpStatusCode.PreconditionFailed or HttpStatusCode.Conflict)
        {
            return false;
        }

        ThrowUnless(status == HttpStatusCode.Created, HttpMethod.Put, ActiveDatasetPath, status);
        return true;
    }

    /// <summary>Turns Thread on, which starts the network of the active dataset.</summary>
    public async Task EnableAsync(CancellationToken cancellationToken)
    {
        var (status, _) = await _connection.SendAsync(HttpMethod.Put, StatePath, Json, "\"enable\"", onlyIfAbsent: false, cancellationToken)
            .ConfigureAwait(false);
        ThrowUnless(status == HttpStatusCode.OK, HttpMethod.Put, StatePath, status);
    }

    public void Dispose() => _connection.Dispose();

    private Task<(HttpStatusCode Status, string Body)> GetAsync(string path, string accept, CancellationToken cancellationToken)
        => _connection.SendAsync(HttpMethod.Get, path, accept, json: null, onlyIfAbsent: false, cancellationToken);

    private static void ThrowUnless(bool isExpected, HttpMethod method, string path, HttpStatusCode status)
    {
        if (!isExpected)
        {
            throw new ThreadBorderRouterException(string.Create(CultureInfo.InvariantCulture,
                $"The Thread border router answered {method} /{path} with status {(int)status}."));
        }
    }

    private static string ReadText(string path, string body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            return document.RootElement.ValueKind == JsonValueKind.String
                ? document.RootElement.GetString()!
                : throw CreateInvalidAnswerException(path);
        }
        catch (JsonException)
        {
            throw CreateInvalidAnswerException(path);
        }
    }

    /// <summary>Gets whether a state is a short lower-case word, which can be shown; anything else is not quoted.</summary>
    private static bool IsStateName(string state) => state.Length is > 0 and <= 16 && state.All(char.IsAsciiLetterLower);

    private static ThreadBorderRouterException CreateInvalidAnswerException(string path)
        => new($"The Thread border router's answer to /{path} is not valid.");
}
