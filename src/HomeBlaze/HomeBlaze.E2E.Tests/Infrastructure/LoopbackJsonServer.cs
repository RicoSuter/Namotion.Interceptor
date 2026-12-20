using System.Net;
using System.Text;
using Namotion.Interceptor.Testing;

namespace HomeBlaze.E2E.Tests.Infrastructure;

/// <summary>Answers every request with the same JSON, on a free port of the loopback address.</summary>
internal sealed class LoopbackJsonServer : IAsyncDisposable
{
    private readonly HttpListener _listener = new();
    private readonly byte[] _body;
    private readonly Task _serving;

    public LoopbackJsonServer(string json)
    {
        _body = Encoding.UTF8.GetBytes(json);
        var port = LoopbackPorts.StartOnFreePort(port =>
        {
            _listener.Prefixes.Clear();
            _listener.Prefixes.Add($"http://127.0.0.1:{port}/");
            _listener.Start();
        });
        Url = $"http://127.0.0.1:{port}/status";
        _serving = ServeAsync();
    }

    /// <summary>The URL to read the JSON from.</summary>
    public string Url { get; }

    public async ValueTask DisposeAsync()
    {
        _listener.Stop();
        await _serving;
        _listener.Close();
    }

    private async Task ServeAsync()
    {
        while (_listener.IsListening)
        {
            HttpListenerContext context;
            try
            {
                context = await _listener.GetContextAsync();
            }
            catch (Exception exception) when (exception is HttpListenerException or ObjectDisposedException or InvalidOperationException)
            {
                // Stopped.
                return;
            }

            try
            {
                context.Response.ContentType = "application/json";
                context.Response.ContentLength64 = _body.Length;
                await context.Response.OutputStream.WriteAsync(_body);
                context.Response.Close();
            }
            catch (Exception exception) when (exception is HttpListenerException or IOException or ObjectDisposedException)
            {
                // The client went away; the next one is served all the same.
                context.Response.Abort();
            }
        }
    }
}
