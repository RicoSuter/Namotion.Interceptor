using System.Net.Sockets;
using Namotion.Devices.RtspCameras.H264;
using Rtsp;
using Rtsp.Messages;

namespace Namotion.Devices.RtspCameras.Rtsp;

/// <summary>
/// A connection to one H.264 stream of a camera, over TCP. Every failure is a <see cref="CameraException"/> with a
/// message for the user, which names only the host and the port of the address.
/// </summary>
internal sealed class RtspConnection : IAsyncDisposable
{
    private const string NotAnswered = "did not answer.";
    private const string Stopped = "stopped sending video.";
    private const string Unreadable = "sent data that cannot be read.";

    private const int MaximumEchoedLength = 2 * 1024; // Of an address or session, most of which the camera chooses

    private static readonly TimeSpan AnswerTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan PacketTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan TeardownTimeout = TimeSpan.FromSeconds(1);

    private readonly RtspConnectionOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly RtspLogin _login;
    private readonly ITimer _packetTimer;
    private readonly CancellationTokenSource _closing = new();
    private readonly FrameQueue _frames = new();

    private LimitedTransport? _transport;
    private RtspListener? _listener;
    private string _streamUrl = "";
    private string? _session;
    private Task _keepingAlive = Task.CompletedTask;
    private bool _isLoginRefused; // Read only after _keepingAlive has ended
    private Task _writing = Task.CompletedTask;
    private volatile VideoTrack? _track;
    private volatile TaskCompletionSource<RtspResponse?>? _pendingAnswer; // Null when the connection ends
    private volatile CameraException? _failure;

    private RtspConnection(RtspConnectionOptions options, TimeProvider timeProvider)
    {
        _options = options;
        _timeProvider = timeProvider;
        _login = new RtspLogin(options);
        _packetTimer = timeProvider.CreateTimer(_ =>
        {
            End(_options.CreateException(Stopped));
            _transport?.Dispose();
        }, null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    /// <summary>The format of the pictures, known at the latest when <see cref="ReadFramesAsync"/> returns the first one.</summary>
    public H264Format? Format => _track?.Format;

    /// <summary>Connects, logs in and starts the video.</summary>
    public static async Task<RtspConnection> OpenAsync(RtspConnectionOptions options, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        var connection = new RtspConnection(options, timeProvider);
        try
        {
            await connection.ConnectAsync(cancellationToken).ConfigureAwait(false);
            await connection.PlayAsync(cancellationToken).ConfigureAwait(false);
            return connection;
        }
        catch (Exception exception)
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            if (exception is CameraException || (exception is OperationCanceledException && cancellationToken.IsCancellationRequested))
            {
                throw;
            }

            // Without the inner exception for unreadable data, because its text can contain what the camera sent.
            throw exception is SocketException or IOException or TimeoutException or OperationCanceledException
                ? options.CreateException(NotAnswered, exception)
                : options.CreateException(Unreadable);
        }
    }

    /// <summary>
    /// Returns the pictures from the first key frame on, for a single reader. Ends only with a <see cref="CameraException"/>,
    /// also after the disposal, or with the cancellation.
    /// </summary>
    public IAsyncEnumerable<H264Frame> ReadFramesAsync(CancellationToken cancellationToken) => _frames.ReadAllAsync(cancellationToken);

    /// <summary>Ends the session of the camera, which can take up to a second, and closes the connection.</summary>
    public async ValueTask DisposeAsync()
    {
        if (_closing.IsCancellationRequested)
        {
            return;
        }

        await _closing.CancelAsync().ConfigureAwait(false);
        await _keepingAlive.ConfigureAwait(false);
        _closing.Dispose();
        await TeardownAsync().ConfigureAwait(false);

        End(_options.CreateException(Stopped));
        await _packetTimer.DisposeAsync().ConfigureAwait(false);
        _listener?.Dispose();
    }

    private async Task ConnectAsync(CancellationToken cancellationToken)
    {
        _transport = await LimitedTransport.ConnectAsync(_options, OnStreamClosed, AnswerTimeout, _timeProvider, cancellationToken).ConfigureAwait(false);
        _listener = new RtspListener(_transport) { ReuseDataMessages = true };
        _listener.MessageReceived += OnMessageReceived;
        _listener.DataReceived += OnDataReceived;
        _listener.Start();
    }

    private async Task PlayAsync(CancellationToken cancellationToken)
    {
        // SharpRTSP writes Uri.ToString() into a request, which unescapes characters, so URLs are passed on as text.
        var url = _options.Url.GetComponents(UriComponents.HttpRequestUrl, UriFormat.UriEscaped);
        var answer = await SendAsync("DESCRIBE", url, cancellationToken, "Accept", "application/sdp").ConfigureAwait(false);
        var video = VideoDescription.Read(answer, url, _options);

        var setup = await SendAsync("SETUP", video.TrackUrl, cancellationToken, "Transport", "RTP/AVP/TCP;unicast;interleaved=0-1").ConfigureAwait(false);
        _streamUrl = video.StreamUrl;
        _session = setup.Session;
        _track = new VideoTrack(video, setup, _options);

        _transport!.Stream.AllowVideo();
        await SendAsync("PLAY", _streamUrl, cancellationToken).ConfigureAwait(false);
        _packetTimer.Change(PacketTimeout, Timeout.InfiniteTimeSpan);

        // Early enough that a lost one can be repeated before the session ends.
        _keepingAlive = KeepAliveAsync(TimeSpan.FromSeconds(Math.Clamp(setup.Timeout, 5, 120) * 0.4), _closing.Token);
    }

    private async Task KeepAliveAsync(TimeSpan interval, CancellationToken cancellationToken)
    {
        var next = Task.Delay(interval, _timeProvider, cancellationToken);
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await next.ConfigureAwait(false);

                // From the start of the request, which is given up when the next one is due, so a missing answer delays nothing.
                next = Task.Delay(interval, _timeProvider, cancellationToken);
                using var timeout = new CancellationTokenSource(interval, _timeProvider);
                using var sending = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
                await SendAsync("OPTIONS", _streamUrl, sending.Token).ConfigureAwait(false);
            }
            catch (CameraException exception) when (exception.IsLoginRefused)
            {
                // Repeating it could lock the account of the camera. The video plays on until the camera ends the session.
                return;
            }
            catch (Exception)
            {
                // Some cameras play on without answering. When the video ends, the limit without packets notices it.
            }
        }
    }

    /// <summary>Some cameras keep a session after the connection is closed, and allow only a few of them.</summary>
    private async Task TeardownAsync()
    {
        if (_session is null || _failure is not null || _isLoginRefused)
        {
            return;
        }

        // Waits for the answer, because closing with unread video resets the connection, which can overtake the request.
        using var timeout = new CancellationTokenSource(TeardownTimeout, _timeProvider);
        try
        {
            await SendAsync("TEARDOWN", _streamUrl, timeout.Token).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // The camera ends the session by itself after a while.
        }
    }

    private async Task<RtspResponse> SendAsync(string method, string url, CancellationToken cancellationToken, string? header = null, string? value = null)
    {
        var request = new RtspRequest { Command = $"{method} {url} RTSP/1.0" };
        if (header is not null)
        {
            request.Headers[header] = value;
        }

        if (_session is not null)
        {
            request.Headers["Session"] = _session;
        }

        var answer = await SendAuthorizedAsync(request, method, url, cancellationToken).ConfigureAwait(false);
        if (answer.ReturnCode == 401)
        {
            // Once per request, because the camera can also want a new login after a while. Without a new challenge that is
            // the refusal, and Accept throws.
            _isLoginRefused = true;
            _login.Accept(answer);
            _isLoginRefused = false;
            answer = await SendAuthorizedAsync(request, method, url, cancellationToken).ConfigureAwait(false);
        }

        if (answer.ReturnCode is 401 or 403)
        {
            _isLoginRefused = true;
            throw _options.CreateLoginRefusedException();
        }

        return answer.ReturnCode is >= 200 and < 300 ? answer : throw _options.CreateException($"answered with error {answer.ReturnCode}.");
    }

    private async Task<RtspResponse> SendAuthorizedAsync(RtspRequest request, string method, string url, CancellationToken cancellationToken)
    {
        if (url.Length > MaximumEchoedLength || _session?.Length > MaximumEchoedLength)
        {
            throw _options.CreateException(Unreadable);
        }

        _login.Authorize(request, method, url);

        // Published before the check of the failure, and End does it the other way around, so one of both sees the other.
        var pendingAnswer = new TaskCompletionSource<RtspResponse?>(request, TaskCreationOptions.RunContinuationsAsynchronously);
        Interlocked.Exchange(ref _pendingAnswer, pendingAnswer);
        if (_failure is null)
        {
            // On another thread, because writing blocks while the camera does not read. One after the other, also after a
            // canceled request, because SharpRTSP numbers the requests without a lock.
            _writing = _writing.ContinueWith(_ => Write(request, pendingAnswer), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
        }
        else
        {
            pendingAnswer.TrySetResult(null);
        }

        var answer = await pendingAnswer.Task.WaitAsync(AnswerTimeout, _timeProvider, cancellationToken).ConfigureAwait(false);
        return answer ?? throw _failure ?? _options.CreateException(NotAnswered);
    }

    private void Write(RtspRequest request, TaskCompletionSource<RtspResponse?> pendingAnswer)
    {
        try
        {
            if (_listener!.SendMessage(request))
            {
                return;
            }
        }
        catch (Exception)
        {
            // The connection is closed, or the camera did not read for too long.
        }

        pendingAnswer.TrySetResult(null);
    }

    private void OnMessageReceived(object? sender, RtspChunkEventArgs e)
    {
        if (e.Message is RtspMessage message && RtspLogin.HasLongChallenge(message))
        {
            throw _options.CreateException(Unreadable); // Closes the stream
        }

        // Other messages count toward the limit, so a flood of them ends the connection. The video between short ones resets it.
        if (e.Message is not RtspResponse { OriginalRequest: not null } answer)
        {
            return;
        }

        _transport!.Stream.ResetLimit(answer.Data.Length);
        if (_pendingAnswer is { } pendingAnswer && answer.OriginalRequest == pendingAnswer.Task.AsyncState)
        {
            pendingAnswer.TrySetResult(answer);
        }
    }

    private void OnDataReceived(object? sender, RtspChunkEventArgs e)
    {
        _transport!.Stream.ResetLimit(e.Message.Data.Length);
        try
        {
            if (e.Message is not RtspData data || _track?.TryAdd(data, out var frame) != true)
            {
                return;
            }

            _packetTimer.Change(PacketTimeout, Timeout.InfiniteTimeSpan);
            if (frame is not null && !_frames.TryAdd(frame))
            {
                throw _options.CreateException("sends its video faster than it can be processed.");
            }
        }
        catch (Exception exception)
        {
            // SharpRTSP swallows the exception, but stops reading and closes the stream.
            End(exception as CameraException ?? _options.CreateException(Unreadable));
            throw;
        }
    }

    private void OnStreamClosed()
    {
        // SharpRTSP also closes the stream, without telling why, when it cannot read what the camera sent.
        var endedProblem = _track is null ? NotAnswered : Stopped;
        End(_options.CreateException(_transport!.Stream.HasEnded ? endedProblem : Unreadable));
    }

    /// <summary>Ends the reader and a pending request. Only the first failure counts.</summary>
    private void End(CameraException exception)
    {
        var failure = Interlocked.CompareExchange(ref _failure, exception, null) ?? exception;
        _frames.End(failure);
        _pendingAnswer?.TrySetResult(null);
    }
}
