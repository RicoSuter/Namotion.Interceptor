using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Namotion.Devices.Shelly.Scripts;

/// <summary>
/// Brings the scripts on a Shelly device to the wanted state for one <see cref="ShellyScriptDefinition"/>.
/// </summary>
/// <remarks>
/// A script is HomeBlaze's when it has the definition's name and its first line is the definition's
/// <see cref="ShellyScriptDefinition.ManagedHeader"/>, or its code is empty (a create interrupted before the first
/// upload). A copy is any other script whose first line is that header or starts with the hand-installed marker.
/// All other scripts, including those of other definitions, are never changed. The scripts are listed once per
/// synchronization with <see cref="ListAsync"/> and passed to every definition; the list does not follow the changes a
/// definition makes.
/// </remarks>
internal static class ShellyScriptSynchronizer
{
    internal const int CodeChunkSize = 1024;

    private const int ReadPageSize = 2048;

    /// <summary>
    /// Lists the scripts on the device.
    /// </summary>
    /// <returns>The scripts, or null when the firmware of the device has no scripts.</returns>
    /// <exception cref="ShellyRpcException">The call failed.</exception>
    /// <exception cref="HttpRequestException">The device could not be reached.</exception>
    public static async Task<IReadOnlyList<ShellyDeviceScript>?> ListAsync(ShellyRpcClient rpc, CancellationToken cancellationToken)
    {
        JsonElement result;
        try
        {
            result = await rpc.CallAsync("Script.List", null, cancellationToken);
        }
        catch (ShellyRpcException exception) when (exception.IsMethodNotFound)
        {
            return null;
        }

        var scripts = new List<ShellyDeviceScript>();
        foreach (var script in result.GetProperty("scripts").EnumerateArray())
        {
            scripts.Add(new ShellyDeviceScript(
                script.GetProperty("id").GetInt32(),
                script.TryGetProperty("name", out var name) && name.ValueKind == JsonValueKind.String ? name.GetString()! : string.Empty,
                script.TryGetProperty("enable", out var enable) && enable.ValueKind == JsonValueKind.True,
                script.TryGetProperty("running", out var running) && running.ValueKind == JsonValueKind.True));
        }

        return scripts;
    }

    /// <summary>
    /// Makes sure exactly one HomeBlaze script with the current code exists, runs on startup and runs.
    /// </summary>
    /// <param name="rpc">The RPC client of the device.</param>
    /// <param name="definition">The script to install.</param>
    /// <param name="scripts">The scripts that <see cref="ListAsync"/> returned in this synchronization.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <exception cref="ShellyRpcException">An RPC call failed.</exception>
    /// <exception cref="HttpRequestException">The device could not be reached.</exception>
    public static async Task<ShellyScriptSyncResult> InstallAsync(
        ShellyRpcClient rpc, ShellyScriptDefinition definition, IReadOnlyList<ShellyDeviceScript>? scripts, CancellationToken cancellationToken)
    {
        if (scripts == null)
            return new ShellyScriptSyncResult(ShellyScriptState.Unsupported, null, "The firmware of this device does not support scripts");

        var candidates = new List<(ShellyDeviceScript Script, bool IsCopy)>();
        foreach (var script in scripts)
        {
            var kind = await ClassifyAsync(rpc, definition, script, cancellationToken);
            switch (kind)
            {
                case ScriptKind.HomeBlaze:
                    candidates.Add((script, false));
                    break;
                case ScriptKind.Copy:
                    candidates.Add((script, true));
                    break;
                case ScriptKind.ForeignWithHomeBlazeName:
                    return new ShellyScriptSyncResult(ShellyScriptState.Failed, null,
                        $"A script named '{definition.Name}' that HomeBlaze did not upload exists, rename or delete it on the device");
            }
        }

        if (candidates.Count > 1)
            return new ShellyScriptSyncResult(ShellyScriptState.Failed, null, "More than one copy found, delete all but one on the device");

        if (candidates.Count == 0)
        {
            var created = await rpc.CallAsync("Script.Create", new JsonObject { ["name"] = definition.Name }, cancellationToken);
            var id = created.GetProperty("id").GetInt32();
            await UploadAsync(rpc, id, definition.UploadedCode, cancellationToken);
            await rpc.CallAsync("Script.Start", IdParameters(id), cancellationToken);
            await SetConfigAsync(rpc, id, new JsonObject { ["enable"] = true }, cancellationToken);
            return new ShellyScriptSyncResult(ShellyScriptState.Running, id, null);
        }

        var (existing, isCopy) = candidates[0];
        var isRunning = existing.IsRunning;

        // Renaming first means an interrupted takeover is found again on the next sync, as HomeBlaze's or as a copy.
        if (isCopy)
            await SetConfigAsync(rpc, existing.Id, new JsonObject { ["name"] = definition.Name }, cancellationToken);

        var code = await ReadCodeAsync(rpc, existing.Id, cancellationToken);
        if (code != definition.UploadedCode)
        {
            if (isRunning)
            {
                await rpc.CallAsync("Script.Stop", IdParameters(existing.Id), cancellationToken);
                isRunning = false;
            }

            await UploadAsync(rpc, existing.Id, definition.UploadedCode, cancellationToken);
        }

        // Start first: a start refused at the device's limit of running scripts must not leave an enabled script behind.
        if (!isRunning)
            await rpc.CallAsync("Script.Start", IdParameters(existing.Id), cancellationToken);

        if (!existing.IsEnabled)
            await SetConfigAsync(rpc, existing.Id, new JsonObject { ["enable"] = true }, cancellationToken);

        return new ShellyScriptSyncResult(ShellyScriptState.Running, existing.Id, null);
    }

    /// <summary>
    /// Stops and deletes the HomeBlaze scripts of the definition; copies and other scripts are not touched.
    /// </summary>
    /// <param name="rpc">The RPC client of the device.</param>
    /// <param name="definition">The script to remove.</param>
    /// <param name="scripts">The scripts that <see cref="ListAsync"/> returned in this synchronization.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <exception cref="ShellyRpcException">An RPC call failed.</exception>
    /// <exception cref="HttpRequestException">The device could not be reached.</exception>
    public static async Task RemoveAsync(
        ShellyRpcClient rpc, ShellyScriptDefinition definition, IReadOnlyList<ShellyDeviceScript>? scripts, CancellationToken cancellationToken)
    {
        if (scripts == null)
            return;

        foreach (var script in scripts.Where(script => script.Name == definition.Name))
        {
            if (await ClassifyAsync(rpc, definition, script, cancellationToken) != ScriptKind.HomeBlaze)
                continue;

            if (script.IsRunning)
                await rpc.CallAsync("Script.Stop", IdParameters(script.Id), cancellationToken);

            await rpc.CallAsync("Script.Delete", IdParameters(script.Id), cancellationToken);
        }
    }

    private static async Task<ScriptKind> ClassifyAsync(
        ShellyRpcClient rpc, ShellyScriptDefinition definition, ShellyDeviceScript script, CancellationToken cancellationToken)
    {
        // One more than the longest prefix compared, so a first line that only starts with the header does not match it.
        var headLength = Math.Max(definition.ManagedHeader.Length, Encoding.UTF8.GetByteCount(definition.HandInstalledMarker)) + 1;
        var head = await rpc.CallAsync("Script.GetCode", new JsonObject
        {
            ["id"] = script.Id,
            ["offset"] = 0,
            ["len"] = headLength
        }, cancellationToken);

        var data = ReadData(head);
        var left = ReadLeft(head);
        var isNamed = script.Name == definition.Name;

        // A page boundary can split a multi-byte character, so the head of a user's own script may be undecodable.
        if (data == null)
            return isNamed ? ScriptKind.ForeignWithHomeBlazeName : ScriptKind.Foreign;

        var newLineIndex = data.IndexOf('\n');
        var firstLine = newLineIndex >= 0 ? data[..newLineIndex] : data;
        var hasManagedHeader = firstLine == definition.ManagedHeader;

        if (isNamed && (hasManagedHeader || (data.Length == 0 && left == 0)))
            return ScriptKind.HomeBlaze;
        if (hasManagedHeader || firstLine.StartsWith(definition.HandInstalledMarker, StringComparison.Ordinal))
            return ScriptKind.Copy;
        return isNamed ? ScriptKind.ForeignWithHomeBlazeName : ScriptKind.Foreign;
    }

    /// <returns>The code, or null when a page could not be decoded (the code then counts as differing).</returns>
    private static async Task<string?> ReadCodeAsync(ShellyRpcClient rpc, int id, CancellationToken cancellationToken)
    {
        var code = new StringBuilder();
        var offset = 0;
        while (true)
        {
            var page = await rpc.CallAsync("Script.GetCode", new JsonObject
            {
                ["id"] = id,
                ["offset"] = offset,
                ["len"] = ReadPageSize
            }, cancellationToken);

            var data = ReadData(page);
            if (data == null)
                return null;

            code.Append(data);
            offset += Encoding.UTF8.GetByteCount(data);

            // An empty page with bytes left would loop forever; the partial code then differs and is uploaded again.
            if (ReadLeft(page) <= 0 || data.Length == 0)
                return code.ToString();
        }
    }

    /// <returns>The page data, an empty string when absent, or null when it is not valid UTF-8.</returns>
    private static string? ReadData(JsonElement page)
    {
        if (page.ValueKind != JsonValueKind.Object || !page.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.String)
            return string.Empty;

        try
        {
            return data.GetString();
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    private static int ReadLeft(JsonElement page) =>
        page.ValueKind == JsonValueKind.Object && page.TryGetProperty("left", out var left) && left.TryGetInt32(out var value) ? value : 0;

    private static async Task UploadAsync(ShellyRpcClient rpc, int id, string code, CancellationToken cancellationToken)
    {
        for (var offset = 0; offset < code.Length; offset += CodeChunkSize)
        {
            await rpc.CallAsync("Script.PutCode", new JsonObject
            {
                ["id"] = id,
                ["code"] = code.Substring(offset, Math.Min(CodeChunkSize, code.Length - offset)),
                ["append"] = offset > 0
            }, cancellationToken);
        }
    }

    private static Task<JsonElement> SetConfigAsync(ShellyRpcClient rpc, int id, JsonObject config, CancellationToken cancellationToken) =>
        rpc.CallAsync("Script.SetConfig", new JsonObject { ["id"] = id, ["config"] = config }, cancellationToken);

    private static JsonObject IdParameters(int id) => new() { ["id"] = id };

    private enum ScriptKind
    {
        HomeBlaze,
        Copy,
        ForeignWithHomeBlazeName,
        Foreign
    }
}
