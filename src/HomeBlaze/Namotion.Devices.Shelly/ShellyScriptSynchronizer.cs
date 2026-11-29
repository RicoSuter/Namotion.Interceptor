using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Namotion.Devices.Shelly;

/// <summary>
/// Brings the scripts on a Shelly device to the wanted state for one <see cref="ShellyScriptDefinition"/>.
/// </summary>
/// <remarks>
/// A script is HomeBlaze's when it has the definition's name and its first line is
/// <see cref="ShellyScriptDefinition.ManagedHeader"/>, or its code is empty (a create interrupted before the first
/// upload). A copy is any other script whose first line is the managed header or starts with the hand-installed marker.
/// All other scripts are never changed.
/// </remarks>
internal static class ShellyScriptSynchronizer
{
    internal const int CodeChunkSize = 1024;

    private const int ReadPageSize = 2048;
    private const int HeadLength = 128;

    /// <summary>
    /// Makes sure exactly one HomeBlaze script with the current code exists, runs on startup and runs.
    /// </summary>
    /// <exception cref="ShellyRpcException">An RPC call failed.</exception>
    /// <exception cref="HttpRequestException">The device could not be reached.</exception>
    public static async Task<ShellyScriptSyncResult> InstallAsync(
        ShellyRpcClient rpc, ShellyScriptDefinition definition, bool isSupported, CancellationToken cancellationToken)
    {
        if (!isSupported)
            return new ShellyScriptSyncResult(ShellyScriptState.Unsupported, null, definition.UnsupportedMessage);

        var scripts = await TryListAsync(rpc, cancellationToken);
        if (scripts == null)
            return new ShellyScriptSyncResult(ShellyScriptState.Unsupported, null, "The firmware of this device does not support scripts");

        var candidates = new List<(DeviceScript Script, bool IsCopy)>();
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
            await SetConfigAsync(rpc, id, new JsonObject { ["enable"] = true }, cancellationToken);
            await rpc.CallAsync("Script.Start", IdParameters(id), cancellationToken);
            return new ShellyScriptSyncResult(ShellyScriptState.Running, id, null);
        }

        var (existing, isCopy) = candidates[0];
        var isRunning = existing.IsRunning;

        // Renaming first makes an interrupted takeover look like a HomeBlaze script with differing code.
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

        if (!existing.IsEnabled)
            await SetConfigAsync(rpc, existing.Id, new JsonObject { ["enable"] = true }, cancellationToken);

        if (!isRunning)
            await rpc.CallAsync("Script.Start", IdParameters(existing.Id), cancellationToken);

        return new ShellyScriptSyncResult(ShellyScriptState.Running, existing.Id, null);
    }

    /// <summary>
    /// Stops and deletes the HomeBlaze scripts of the definition; copies and other scripts are not touched.
    /// </summary>
    /// <exception cref="ShellyRpcException">An RPC call failed.</exception>
    /// <exception cref="HttpRequestException">The device could not be reached.</exception>
    public static async Task RemoveAsync(ShellyRpcClient rpc, ShellyScriptDefinition definition, CancellationToken cancellationToken)
    {
        var scripts = await TryListAsync(rpc, cancellationToken);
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

    private static async Task<List<DeviceScript>?> TryListAsync(ShellyRpcClient rpc, CancellationToken cancellationToken)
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

        var scripts = new List<DeviceScript>();
        foreach (var script in result.GetProperty("scripts").EnumerateArray())
        {
            scripts.Add(new DeviceScript(
                script.GetProperty("id").GetInt32(),
                script.TryGetProperty("name", out var name) && name.ValueKind == JsonValueKind.String ? name.GetString()! : string.Empty,
                script.TryGetProperty("enable", out var enable) && enable.ValueKind == JsonValueKind.True,
                script.TryGetProperty("running", out var running) && running.ValueKind == JsonValueKind.True));
        }

        return scripts;
    }

    private static async Task<ScriptKind> ClassifyAsync(
        ShellyRpcClient rpc, ShellyScriptDefinition definition, DeviceScript script, CancellationToken cancellationToken)
    {
        var head = await rpc.CallAsync("Script.GetCode", new JsonObject
        {
            ["id"] = script.Id,
            ["offset"] = 0,
            ["len"] = HeadLength
        }, cancellationToken);

        var data = head.GetProperty("data").GetString() ?? string.Empty;
        var left = head.GetProperty("left").GetInt32();
        var newLineIndex = data.IndexOf('\n');
        var firstLine = newLineIndex >= 0 ? data[..newLineIndex] : data;
        var hasManagedHeader = firstLine == ShellyScriptDefinition.ManagedHeader;
        var isNamed = script.Name == definition.Name;

        if (isNamed && (hasManagedHeader || (data.Length == 0 && left == 0)))
            return ScriptKind.HomeBlaze;
        if (hasManagedHeader || firstLine.StartsWith(definition.HandInstalledMarker, StringComparison.Ordinal))
            return ScriptKind.Copy;
        return isNamed ? ScriptKind.ForeignWithHomeBlazeName : ScriptKind.Foreign;
    }

    private static async Task<string> ReadCodeAsync(ShellyRpcClient rpc, int id, CancellationToken cancellationToken)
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

            var data = page.GetProperty("data").GetString() ?? string.Empty;
            code.Append(data);
            offset += Encoding.UTF8.GetByteCount(data);

            // An empty page with bytes left would loop forever; the partial code then differs and is uploaded again.
            if (page.GetProperty("left").GetInt32() <= 0 || data.Length == 0)
                return code.ToString();
        }
    }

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

    private sealed record DeviceScript(int Id, string Name, bool IsEnabled, bool IsRunning);
}
