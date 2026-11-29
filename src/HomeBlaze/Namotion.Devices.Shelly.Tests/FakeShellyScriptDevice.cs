using System.Net;
using System.Text;
using System.Text.Json.Nodes;

namespace Namotion.Devices.Shelly.Tests;

/// <summary>
/// Simulates the Script RPCs of a Shelly device over <c>POST /rpc</c> and records the called methods.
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

    public IEnumerable<string> WriteCalls => Calls.Where(call => !ReadMethods.Contains(call));

    public FakeScript Add(string name, string code, bool isEnabled = true, bool isRunning = true)
    {
        var script = new FakeScript { Id = _nextScriptId++, Name = name, Code = code, IsEnabled = isEnabled, IsRunning = isRunning };
        Scripts.Add(script);
        return script;
    }

    public HttpClient CreateClient() => new(this, disposeHandler: false);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = JsonNode.Parse(await request.Content!.ReadAsStringAsync(cancellationToken))!.AsObject();
        var method = body["method"]!.GetValue<string>();
        var parameters = body["params"]?.AsObject() ?? new JsonObject();
        Calls.Add(method);

        if (!SupportsScripts)
            return Error(404, $"No handler for {method}");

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

    private HttpResponseMessage GetCode(JsonObject parameters)
    {
        if (Find(parameters) is not { } script)
            return NotFound(parameters);

        var start = Math.Min(parameters["offset"]?.GetValue<int>() ?? 0, script.Code.Length);
        var length = Math.Min(parameters["len"]?.GetValue<int>() ?? script.Code.Length, script.Code.Length - start);
        return Result(new JsonObject
        {
            ["data"] = script.Code.Substring(start, length),
            ["left"] = script.Code.Length - start - length
        });
    }

    private HttpResponseMessage Create(JsonObject parameters)
    {
        var script = Add(parameters["name"]?.GetValue<string>() ?? $"script_{_nextScriptId}", string.Empty, isEnabled: false, isRunning: false);
        return Result(new JsonObject { ["id"] = script.Id });
    }

    private HttpResponseMessage PutCode(JsonObject parameters)
    {
        if (Find(parameters) is not { } script)
            return NotFound(parameters);
        if (script.IsRunning)
            return Error(-103, "Script is running, stop it before overwriting");

        var code = parameters["code"]!.GetValue<string>();
        script.Code = parameters["append"]?.GetValue<bool>() == true ? script.Code + code : code;
        return Result(new JsonObject { ["len"] = script.Code.Length });
    }

    private HttpResponseMessage SetConfig(JsonObject parameters)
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

    private HttpResponseMessage Start(JsonObject parameters)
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

    private HttpResponseMessage Stop(JsonObject parameters)
    {
        if (Find(parameters) is not { } script)
            return NotFound(parameters);
        if (!script.IsRunning)
            return Error(-103, "Script is not running");

        script.IsRunning = false;
        return Result(new JsonObject { ["was_running"] = true });
    }

    private HttpResponseMessage Delete(JsonObject parameters)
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

    private static HttpResponseMessage NotFound(JsonObject parameters) =>
        Error(-105, $"Argument 'id', value {parameters["id"]} not found!");

    private static HttpResponseMessage Result(JsonNode? result) =>
        Json(new JsonObject { ["id"] = 1, ["src"] = "shellytest", ["result"] = result });

    private static HttpResponseMessage Error(int code, string message) =>
        Json(new JsonObject { ["id"] = 1, ["src"] = "shellytest", ["error"] = new JsonObject { ["code"] = code, ["message"] = message } });

    private static HttpResponseMessage Json(JsonObject body) =>
        new(HttpStatusCode.OK) { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };
}

internal sealed class FakeScript
{
    public required int Id { get; init; }

    public required string Name { get; set; }

    public required string Code { get; set; }

    public bool IsEnabled { get; set; }

    public bool IsRunning { get; set; }
}
