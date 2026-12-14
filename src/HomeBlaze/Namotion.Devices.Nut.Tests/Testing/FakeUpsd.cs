using System.Net;
using System.Net.Sockets;
using System.Text;
using Namotion.Devices.Nut.Protocol;
using Namotion.Interceptor.Testing;

namespace Namotion.Devices.Nut.Tests.Testing;

/// <summary>
/// A minimal NUT <c>upsd</c> on the loopback interface: answers <c>LIST UPS</c>, <c>LIST VAR</c>, <c>USERNAME</c>,
/// <c>PASSWORD</c> and <c>LOGOUT</c> from the data the test sets.
/// </summary>
internal sealed class FakeUpsd : IAsyncDisposable
{
    private readonly object _lock = new();
    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _cancellation = new();
    private readonly Task _acceptLoop;
    private readonly List<TcpClient> _clients = [];
    private readonly List<(string Name, string Description, Dictionary<string, string> Variables)> _upses = [];
    private readonly Dictionary<string, string> _errors = [];
    private readonly List<string> _receivedLines = [];
    private (string User, string Password)? _requiredLogin;
    private int _connectionCount;

    public FakeUpsd()
    {
        TcpListener? listener = null;
        Port = LoopbackPorts.StartOnFreePort(port =>
        {
            listener = new TcpListener(IPAddress.Loopback, port);
            listener.Start();
        });
        _listener = listener!;
        _acceptLoop = Task.Run(AcceptLoopAsync, CancellationToken.None);
    }

    public int Port { get; }

    /// <summary>When set, the server reads requests but never replies.</summary>
    public volatile bool NeverAnswer;

    /// <summary>When set, a <c>LIST</c> reply sends its <c>BEGIN</c> line and then closes the connection.</summary>
    public volatile bool CloseMidResponse;

    public int ConnectionCount => Volatile.Read(ref _connectionCount);

    public IReadOnlyList<string> ReceivedLines
    {
        get
        {
            lock (_lock)
            {
                return _receivedLines.ToArray();
            }
        }
    }

    public void AddUps(string name, string description, Dictionary<string, string> variables)
    {
        lock (_lock)
        {
            _upses.Add((name, description, variables));
        }
    }

    public void SetError(string ups, string code)
    {
        lock (_lock)
        {
            _errors[ups] = code;
        }
    }

    public void RequireLogin(string user, string password)
    {
        lock (_lock)
        {
            _requiredLogin = (user, password);
        }
    }

    public Task DropConnectionsAsync()
    {
        TcpClient[] clients;
        lock (_lock)
        {
            clients = _clients.ToArray();
            _clients.Clear();
        }

        foreach (var client in clients)
        {
            client.Dispose();
        }

        return Task.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        await _cancellation.CancelAsync();
        _listener.Stop();
        await DropConnectionsAsync();
        try
        {
            await _acceptLoop;
        }
        catch (Exception exception) when (exception is OperationCanceledException or SocketException or ObjectDisposedException)
        {
            // The listener was stopped.
        }

        _cancellation.Dispose();
    }

    private async Task AcceptLoopAsync()
    {
        var handlers = new List<Task>();
        try
        {
            while (!_cancellation.IsCancellationRequested)
            {
                var client = await _listener.AcceptTcpClientAsync(_cancellation.Token);
                lock (_lock)
                {
                    _clients.Add(client);
                }

                Interlocked.Increment(ref _connectionCount);
                handlers.Add(HandleAsync(client));
            }
        }
        finally
        {
            await Task.WhenAll(handlers);
        }
    }

    private async Task HandleAsync(TcpClient client)
    {
        try
        {
            using var _ = client;
            var stream = client.GetStream();
            using var reader = new StreamReader(stream, Encoding.UTF8);
            string? user = null;
            while (await reader.ReadLineAsync(_cancellation.Token) is { } line)
            {
                lock (_lock)
                {
                    _receivedLines.Add(line);
                }

                if (NeverAnswer)
                {
                    continue;
                }

                var tokens = NutLineParser.Split(line);
                var (reply, close) = Reply(tokens, ref user);
                if (reply.Length > 0)
                {
                    await stream.WriteAsync(Encoding.UTF8.GetBytes(reply), _cancellation.Token);
                }

                if (close)
                {
                    return;
                }
            }
        }
        catch (Exception exception) when (exception is IOException or ObjectDisposedException or SocketException or OperationCanceledException)
        {
            // The client or the test ended the connection.
        }
    }

    private (string Reply, bool Close) Reply(IReadOnlyList<string> tokens, ref string? user)
    {
        lock (_lock)
        {
            switch (tokens)
            {
                case ["LIST", "UPS"]:
                    return CloseMidResponse
                        ? ("BEGIN LIST UPS\n", true)
                        : (string.Concat(
                            ["BEGIN LIST UPS\n", .. _upses.Select(ups => $"UPS {ups.Name} {NutLineParser.Quote(ups.Description)}\n"), "END LIST UPS\n"]), false);

                case ["LIST", "VAR", var name]:
                    if (_errors.TryGetValue(name, out var code))
                    {
                        return ($"ERR {code}\n", false);
                    }

                    var entry = _upses.FirstOrDefault(ups => ups.Name == name);
                    if (entry.Name is null)
                    {
                        return ("ERR UNKNOWN-UPS\n", false);
                    }

                    return CloseMidResponse
                        ? ($"BEGIN LIST VAR {name}\n", true)
                        : (string.Concat(
                            [$"BEGIN LIST VAR {name}\n", .. entry.Variables.Select(pair => $"VAR {name} {pair.Key} {NutLineParser.Quote(pair.Value)}\n"), $"END LIST VAR {name}\n"]), false);

                case ["USERNAME", var value]:
                    user = value;
                    return ("OK\n", false);

                case ["PASSWORD", var value]:
                    return _requiredLogin is { } required && (required.User != user || required.Password != value)
                        ? ("ERR ACCESS-DENIED\n", false)
                        : ("OK\n", false);

                case ["LOGOUT"]:
                    return ("OK Goodbye\n", true);

                default:
                    return ("ERR UNKNOWN-COMMAND\n", false);
            }
        }
    }
}
