using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Namotion.Matter.Testing;

/// <summary>
/// The REST API of an OpenThread Border Router (v2026.12.0): a dataset is written only while Thread is off, else 409,
/// and with <c>If-None-Match: *</c> only when there is none, else 412. The keys of its networks are random.
/// </summary>
/// <remarks>
/// A request to create a network must hold exactly <c>networkName</c>, <c>panId</c> and <c>channel</c>, else 400, also
/// for a body that is not JSON. The real border router reads its dataset keys case-sensitively, takes null as leaving a
/// value out and silently ignores a key it does not know, so a misspelled key would create a network with a value the
/// client did not ask for.
/// </remarks>
public sealed class FakeThreadBorderRouter : IAsyncDisposable
{
    private readonly Lock _lock = new();
    private WebApplication _application = null!;
    private string? _socketPath;
    private string? _dataset;
    private string _state = "disabled";
    private (string NetworkName, ushort PanId, int Channel)? _requestedNetwork;

    private FakeThreadBorderRouter()
    {
    }

    /// <summary>Gets the URL of its REST API, as a Matter controller takes it.</summary>
    public string Url { get; private set; } = null!;

    public string Firmware { get; set; } = "SL-OPENTHREAD/2.7.2.0";

    /// <summary>Gets or sets the active dataset as hex TLVs, or null without a network.</summary>
    public string? Dataset
    {
        get
        {
            lock (_lock)
            {
                return _dataset;
            }
        }

        set
        {
            lock (_lock)
            {
                _dataset = value;
            }
        }
    }

    public string State
    {
        get
        {
            lock (_lock)
            {
                return _state;
            }
        }

        set
        {
            lock (_lock)
            {
                _state = value;
            }
        }
    }

    /// <summary>Gets or sets the name the border router gives a network it creates, or null for the requested one.</summary>
    public string? CreatedNetworkName { get; set; }

    /// <summary>Gets the values of the last request that created a network, or null before one.</summary>
    public (string NetworkName, ushort PanId, int Channel)? RequestedNetwork
    {
        get
        {
            lock (_lock)
            {
                return _requestedNetwork;
            }
        }
    }

    /// <summary>Answers a request instead of the fake border router when it returns true, for example with an error.</summary>
    public Func<HttpContext, Task<bool>>? Override { get; set; }

    /// <summary>Gets the requests as "METHOD path".</summary>
    public Channel<string> Requests { get; } = Channel.CreateUnbounded<string>();

    /// <summary>Creates a dataset with random keys, and a PAN ID only when one is given.</summary>
    public static string CreateDataset(string networkName, string? extendedPanId = null, ushort? panId = null, byte channel = 15)
    {
        var dataset = new List<byte>();
        Add(14, [0, 0, 0, 0, 0, 1, 0, 0]);
        Add(0, [0, 0, channel]);
        if (panId is { } value)
        {
            Add(1, [(byte)(value >> 8), (byte)value]);
        }

        Add(2, extendedPanId is null ? RandomNumberGenerator.GetBytes(8) : Convert.FromHexString(extendedPanId));
        Add(3, Encoding.UTF8.GetBytes(networkName));
        Add(4, RandomNumberGenerator.GetBytes(16));
        Add(5, RandomNumberGenerator.GetBytes(16));
        return Convert.ToHexStringLower(dataset.ToArray());

        void Add(byte type, byte[] value)
        {
            dataset.Add(type);
            dataset.Add((byte)value.Length);
            dataset.AddRange(value);
        }
    }

    /// <summary>Starts it on a loopback port, or on a Unix socket in the temporary directory.</summary>
    public static async Task<FakeThreadBorderRouter> StartAsync(bool useUnixSocket = false)
    {
        var router = new FakeThreadBorderRouter
        {
            _socketPath = useUnixSocket ? Path.Combine(Path.GetTempPath(), $"otbr-{Guid.NewGuid():N}.sock") : null
        };
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(options =>
        {
            if (router._socketPath is { } socketPath)
            {
                options.ListenUnixSocket(socketPath);
            }
            else
            {
                options.Listen(IPAddress.Loopback, 0);
            }
        });

        router._application = builder.Build();
        router._application.Run(router.HandleAsync);
        await router._application.StartAsync();
        router.Url = router._socketPath is not null
            ? UnixSocketUrl.FromPath(router._socketPath).ToString()
            : router._application.Services.GetRequiredService<IServer>().Features.GetRequiredFeature<IServerAddressesFeature>().Addresses.Single();
        return router;
    }

    public async ValueTask DisposeAsync()
    {
        await _application.DisposeAsync();
        if (_socketPath is not null)
        {
            File.Delete(_socketPath);
        }
    }

    private static bool IsOnlyIfAbsent(HttpRequest request) => request.Headers.IfNoneMatch == "*";

    private async Task HandleAsync(HttpContext context)
    {
        var request = context.Request;
        Requests.Writer.TryWrite($"{request.Method} {request.Path}");
        if (Override is { } handle && await handle(context))
        {
            return;
        }

        using var reader = new StreamReader(request.Body);
        var body = await reader.ReadToEndAsync(context.RequestAborted);
        var (status, contentType, answer) = (request.Method, request.Path.Value) switch
        {
            ("GET", "/node/state") => (200, "application/json", $"\"{State}\""),
            ("PUT", "/node/state") when body == "\"enable\"" => Enable(),
            ("GET", "/node/coprocessor/version") => (200, "application/json", $"\"{Firmware}\""),
            ("GET", "/node/dataset/active") when request.Headers.Accept == "text/plain" => GetDataset(),
            ("PUT", "/node/dataset/active") when request.ContentType == "application/json" && ReadNetwork(body) is { } network =>
                SetDataset(network, IsOnlyIfAbsent(request)),
            _ => (400, "", "")
        };

        context.Response.StatusCode = status;
        if (answer.Length > 0)
        {
            context.Response.ContentType = contentType;
            await context.Response.WriteAsync(answer, context.RequestAborted);
        }
    }

    private (int Status, string ContentType, string Answer) Enable()
    {
        State = "leader";
        return (200, "", "");
    }

    private (int Status, string ContentType, string Answer) GetDataset()
        => Dataset is { } dataset ? (200, "text/plain", dataset) : (204, "", "");

    private static (string NetworkName, ushort PanId, int Channel)? ReadNetwork(string body)
    {
        JsonNode? node;
        try
        {
            node = JsonNode.Parse(body);
        }
        catch (JsonException)
        {
            return null;
        }

        if (node is not JsonObject { Count: 3 } values
            || !TryRead(values, "networkName", JsonValueKind.String, out string? networkName)
            || !TryRead(values, "panId", JsonValueKind.Number, out ushort panId)
            || !TryRead(values, "channel", JsonValueKind.Number, out byte channel))
        {
            return null;
        }

        return (networkName, panId, channel);
    }

    private static bool TryRead<T>(JsonObject values, string key, JsonValueKind kind, [NotNullWhen(true)] out T? value)
    {
        value = default;
        return values[key] is JsonValue node && node.GetValueKind() == kind && node.TryGetValue(out value);
    }

    private (int Status, string ContentType, string Answer) SetDataset((string NetworkName, ushort PanId, int Channel) network, bool onlyIfAbsent)
    {
        lock (_lock)
        {
            if (_state != "disabled")
            {
                return (409, "", "");
            }

            if (onlyIfAbsent && _dataset is not null)
            {
                return (412, "", "");
            }

            _requestedNetwork = network;
            _dataset = CreateDataset(CreatedNetworkName ?? network.NetworkName, panId: network.PanId, channel: (byte)network.Channel);
            return (201, "", "");
        }
    }
}
