using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Namotion.Devices.Shelly.Authentication;
using Namotion.Devices.Shelly.Scripts;

namespace Namotion.Devices.Shelly.Tests.Scripts;

/// <summary>
/// Simulates the Script RPCs of a Shelly device over <c>POST /rpc</c> and records the called methods. It serves as the
/// handler of an <see cref="HttpClient"/>, or as the <see cref="Testing.FakeShellyServer.RpcHandler"/> of a device with a password.
/// </summary>
internal sealed class FakeShellyScriptDevice : HttpMessageHandler
{
    private const int MaximumRunningScripts = 3;
    private static readonly HashSet<string> ReadMethods = ["Script.List", "Script.GetCode"];

    private int _nextScriptId = 1;

    public List<FakeScript> Scripts { get; } = [];

    public List<string> Calls { get; } = [];

    public bool SupportsScripts { get; set; } = true;

    /// <summary>Fails a call when it returns true for the method and the 1-based number of calls of that method so far.</summary>
    public Func<string, int, bool>? FailWhen { get; set; }

    /// <summary>
    /// Throws the returned exception from the HTTP call, like a connection failure or a timeout, for the method and the
    /// 1-based number of calls of that method so far; null sends the request.
    /// </summary>
    public Func<string, int, Exception?>? ThrowWhen { get; set; }

    public IEnumerable<string> WriteCalls => Calls.Where(call => !ReadMethods.Contains(call));

    public FakeScript Add(string name, string code, bool isEnabled = true, bool isRunning = true)
    {
        var script = new FakeScript { Id = _nextScriptId++, Name = name, Code = code, IsEnabled = isEnabled, IsRunning = isRunning };
        Scripts.Add(script);
        return script;
    }

    public HttpClient CreateClient() => new(this, disposeHandler: false);

    /// <summary>Creates an RPC client without a password, which sends every call to <paramref name="client"/>.</summary>
    public static ShellyRpcClient CreateRpcClient(HttpClient client) =>
        new(new ShellyAuthentication("shelly.test", null, TimeProvider.System, client), client);

    /// <summary>Answers the body of a <c>POST /rpc</c> request with the body of the response.</summary>
    public byte[] Handle(string requestBody)
    {
        var body = JsonNode.Parse(requestBody)!.AsObject();
        var method = body["method"]!.GetValue<string>();
        var parameters = body["params"]?.AsObject() ?? new JsonObject();
        Calls.Add(method);

        if (!SupportsScripts)
            return Error(404, $"No handler for {method}");

        if (ThrowWhen?.Invoke(method, Calls.Count(call => call == method)) is { } exception)
            throw exception;

        if (FailWhen?.Invoke(method, Calls.Count(call => call == method)) == true)
            return Error(-1, $"Injected failure of {method}");

        return method switch
        {
            "Script.List" => Result(new JsonObject
            {
                ["scripts"] = new JsonArray(Scripts.Select(script => (JsonNode)new JsonObject
                {
                    ["id"] = script.Id,
                    ["name"] = script.Name,
                    ["enable"] = script.IsEnabled,
                    ["running"] = script.IsRunning
                }).ToArray())
            }),
            "Script.GetCode" => GetCode(parameters),
            "Script.Create" => Create(parameters),
            "Script.PutCode" => PutCode(parameters),
            "Script.SetConfig" => SetConfig(parameters),
            "Script.Start" => Start(parameters),
            "Script.Stop" => Stop(parameters),
            "Script.Delete" => Delete(parameters),
            _ => Error(404, $"No handler for {method}")
        };
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var content = new ByteArrayContent(Handle(await request.Content!.ReadAsStringAsync(cancellationToken)));
        content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
    }

    private byte[] GetCode(JsonObject parameters)
    {
        if (Find(parameters) is not { } script)
            return NotFound(parameters);

        var requestedOffset = parameters["offset"]?.GetValue<int>() ?? 0;
        if (script.UndecodableFromOffset is { } undecodableOffset
            && requestedOffset + (parameters["len"]?.GetValue<int>() ?? script.Code.Length) > undecodableOffset)
            return SplitCharacterPage(script, undecodableOffset);

        var start = Math.Min(requestedOffset, script.Code.Length);
        var length = Math.Min(parameters["len"]?.GetValue<int>() ?? script.Code.Length, script.Code.Length - start);
        return Result(new JsonObject
        {
            ["data"] = script.Code.Substring(start, length),
            ["left"] = script.Code.Length - start - length
        });
    }

    // A page boundary can cut a multi-byte UTF-8 character in half; the page then holds a lone lead byte, which no C# string can carry.
    private static byte[] SplitCharacterPage(FakeScript script, int offset)
    {
        var prefix = JsonSerializer.Serialize(script.Code[..Math.Min(offset, script.Code.Length)]);
        var body = new List<byte>(Encoding.UTF8.GetBytes($"{{\"id\":1,\"src\":\"shellytest\",\"result\":{{\"data\":{prefix[..^1]}"));
        body.Add(0xC3);
        body.AddRange(Encoding.UTF8.GetBytes("\",\"left\":1}}"));
        return body.ToArray();
    }

    private byte[] Create(JsonObject parameters)
    {
        var script = Add(parameters["name"]?.GetValue<string>() ?? $"script_{_nextScriptId}", string.Empty, isEnabled: false, isRunning: false);
        return Result(new JsonObject { ["id"] = script.Id });
    }

    private byte[] PutCode(JsonObject parameters)
    {
        if (Find(parameters) is not { } script)
            return NotFound(parameters);
        if (script.IsRunning)
            return Error(-103, "Script is running, stop it before overwriting");

        var code = parameters["code"]!.GetValue<string>();
        script.Code = parameters["append"]?.GetValue<bool>() == true ? script.Code + code : code;
        return Result(new JsonObject { ["len"] = script.Code.Length });
    }

    private byte[] SetConfig(JsonObject parameters)
    {
        if (Find(parameters) is not { } script)
            return NotFound(parameters);

        var config = parameters["config"]!.AsObject();
        if (config["name"] is { } name)
            script.Name = name.GetValue<string>();
        if (config["enable"] is { } enable)
            script.IsEnabled = enable.GetValue<bool>();
        return Result(new JsonObject { ["restart_required"] = false });
    }

    private byte[] Start(JsonObject parameters)
    {
        if (Find(parameters) is not { } script)
            return NotFound(parameters);
        if (script.IsRunning)
            return Error(-103, "Script is already running");
        if (Scripts.Count(other => other.IsRunning) >= MaximumRunningScripts)
            return Error(-103, "Maximum number of running scripts reached");

        script.IsRunning = true;
        return Result(new JsonObject { ["was_running"] = false });
    }

    private byte[] Stop(JsonObject parameters)
    {
        if (Find(parameters) is not { } script)
            return NotFound(parameters);
        if (!script.IsRunning)
            return Error(-103, "Script is not running");

        script.IsRunning = false;
        return Result(new JsonObject { ["was_running"] = true });
    }

    private byte[] Delete(JsonObject parameters)
    {
        if (Find(parameters) is not { } script)
            return NotFound(parameters);
        if (script.IsRunning)
            return Error(-103, "Script is running");

        Scripts.Remove(script);
        return Result(null);
    }

    private FakeScript? Find(JsonObject parameters)
    {
        var id = parameters["id"]?.GetValue<int>();
        return Scripts.FirstOrDefault(script => script.Id == id);
    }

    private static byte[] NotFound(JsonObject parameters) =>
        Error(-105, $"Argument 'id', value {parameters["id"]} not found!");

    private static byte[] Result(JsonNode? result) =>
        Json(new JsonObject { ["id"] = 1, ["src"] = "shellytest", ["result"] = result });

    private static byte[] Error(int code, string message) =>
        Json(new JsonObject { ["id"] = 1, ["src"] = "shellytest", ["error"] = new JsonObject { ["code"] = code, ["message"] = message } });

    private static byte[] Json(JsonObject body) => Encoding.UTF8.GetBytes(body.ToJsonString());
}

internal sealed class FakeScript
{
    public required int Id { get; init; }

    public required string Name { get; set; }

    public required string Code { get; set; }

    public bool IsEnabled { get; set; }

    public bool IsRunning { get; set; }

    /// <summary>When set, a Script.GetCode that reaches past this offset returns a page ending in half a UTF-8 character.</summary>
    public int? UndecodableFromOffset { get; set; }
}
