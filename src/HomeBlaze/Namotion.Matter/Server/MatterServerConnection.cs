using System.Net.WebSockets;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Namotion.Matter.Events;
using Namotion.Matter.Server.Protocol;

namespace Namotion.Matter.Server;

/// <summary>
/// One WebSocket connection to a matterjs-server. A single receive loop reads every message, completes the request it
/// answers by <c>message_id</c> and hands each event to the owner. The callbacks run on the receive loop.
/// </summary>
internal sealed class MatterServerConnection : IAsyncDisposable
{
    private readonly TimeSpan _requestTimeout;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger? _logger;
    private readonly MatterServerPendingRequests _pendingRequests = new();
    private readonly Lock _disposeLock = new();

    // Never disposed: a request that races DisposeAsync still releases it.
    private readonly SemaphoreSlim _sendLock = new(1, 1);

    // Disposed last in DisposeAsync; a request that reads its token afterwards fails with ObjectDisposedException.
    private readonly CancellationTokenSource _disposeCancellation = new();

    // Received from only by the receive loop; disposed in DisposeAsync after the loop ended.
    private readonly MatterServerSocket _socket;
    private MatterServerMessageHandler? _messageHandler;
    private Action<Exception> _handleConnectionLost = static _ => { };
    private Task _receiveLoop = Task.CompletedTask;

    // Set once, by the first failure.
    private volatile Exception? _connectionError;

    // Set once, under the dispose lock.
    private volatile Task? _disposeTask;

    // 1 while a send runs, so a send timer that fires once the send completed does nothing.
    private int _sendInProgress;

    // 1 once start_listening was sent.
    private int _listening;

    // True once start_listening answered with the snapshot.
    private volatile bool _isListening;

    private MatterServerConnection(MatterServerSocket socket, MatterServerInfo serverInfo, MatterServerOptions options, ILogger? logger)
    {
        _socket = socket;
        ServerInfo = serverInfo;
        _requestTimeout = options.RequestTimeout;
        _timeProvider = options.TimeProvider;
        _logger = logger;
    }

    /// <summary>
    /// Opens the WebSocket and receives the information the server sends first, both within
    /// <see cref="MatterServerOptions.ConnectTimeout"/>; the options are validated by the caller.
    /// </summary>
    /// <exception cref="ArgumentException">The URL is not supported, see <see cref="MatterServerController.ConnectAsync"/>.</exception>
    /// <exception cref="WebSocketException">The server refused the connection or closed it before sending its information.</exception>
    /// <exception cref="MatterException">The information could not be read, is not a text message or exceeds the maximum message size.</exception>
    /// <exception cref="TimeoutException">Connecting took longer than the connect timeout.</exception>
    /// <exception cref="OperationCanceledException">The caller canceled connecting.</exception>
    public static async Task<MatterServerConnection> ConnectAsync(
        Uri serverUrl, MatterServerOptions options, ILogger? logger, CancellationToken cancellationToken)
    {
        using var timeout = new CancellationTokenSource(options.ConnectTimeout, options.TimeProvider);
        using var connectCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
        try
        {
            var socket = await MatterServerSocket.ConnectAsync(serverUrl, options, connectCancellation.Token).ConfigureAwait(false);
            try
            {
                var serverInfo = await MatterServerMessages.ReceiveServerInfoAsync(socket, connectCancellation.Token).ConfigureAwait(false);
                return new MatterServerConnection(socket, serverInfo, options, logger);
            }
            catch
            {
                // The receive has ended, so the buffer can be returned.
                socket.Dispose();
                throw;
            }
        }
        catch (Exception exception) when (exception is OperationCanceledException or WebSocketException && connectCancellation.IsCancellationRequested)
        {
            // Canceling ends the connect or receive as a cancellation or an aborted socket; the caller sees its own token.
            if (cancellationToken.IsCancellationRequested)
            {
                throw new OperationCanceledException("Connecting to the Matter server was canceled.", exception, cancellationToken);
            }

            throw new TimeoutException($"The Matter server did not accept the connection and send its information within {options.ConnectTimeout}.", exception);
        }
    }

    /// <summary>Gets the information the server sent when the connection opened.</summary>
    public MatterServerInfo ServerInfo { get; }

    /// <summary>Starts the receive loop.</summary>
    /// <param name="handleEvent">Handles an event this client knows.</param>
    /// <param name="handleConnectionLost">Called once with the error when the connection is lost, not when it is disposed.</param>
    public void StartReceiving(Action<MatterControllerEvent> handleEvent, Action<Exception> handleConnectionLost)
    {
        _messageHandler = new MatterServerMessageHandler(_pendingRequests, handleEvent, _logger);
        _handleConnectionLost = handleConnectionLost;
        _receiveLoop = Task.Run(RunReceiveLoopAsync, CancellationToken.None);
    }

    /// <summary>Sends a request and returns its result.</summary>
    /// <param name="command">The command.</param>
    /// <param name="writeArguments">Writes the properties of <c>args</c>, or null for a request without arguments.</param>
    /// <param name="readResult">
    /// Reads the <c>result</c> on the receive loop, or the default element when the answer has none. The element is
    /// only valid during the call, so the delegate clones what it keeps. A read failure fails the request with
    /// <see cref="MatterException"/>.
    /// </param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <param name="withoutTimeout">Whether to wait for the answer without the request timeout, which only commissioning does.</param>
    public async Task<T> SendRequestAsync<T>(
        string command,
        Action<Utf8JsonWriter>? writeArguments,
        Func<JsonElement, T> readResult,
        CancellationToken cancellationToken,
        bool withoutTimeout = false)
    {
        var answer = _pendingRequests.Add(command, readResult, out var messageId);
        try
        {
            // Closing sets its state before it fails the pending requests, so a request registered after that fails here.
            ThrowIfClosed();
            var message = MatterServerMessages.WriteRequest(messageId, command, writeArguments);
            using var waitCancellation = withoutTimeout ? new CancellationTokenSource() : new CancellationTokenSource(_requestTimeout, _timeProvider);

            // Disposed before the source, which waits for a running callback.
            using var callerRegistration = cancellationToken.UnsafeRegister(CancelSource, waitCancellation);
            using var disposeRegistration = _disposeCancellation.Token.UnsafeRegister(CancelSource, waitCancellation);
            try
            {
                await SendAsync(command, message, waitCancellation.Token).ConfigureAwait(false);
                return await answer.WaitAsync(waitCancellation.Token).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is OperationCanceledException or WebSocketException && _disposeCancellation.IsCancellationRequested)
            {
                // A connection that was lost before it was disposed fails with that loss, also when the disposal ends the wait.
                throw MatterServerPendingRequests.CreateClosedException(_connectionError);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                throw new TimeoutException($"The Matter server did not answer '{command}' within {_requestTimeout}.");
            }
            catch (OperationCanceledException exception) when (exception.CancellationToken != cancellationToken)
            {
                // The wait observed the request's own token; the caller sees its own.
                throw new OperationCanceledException(exception.Message, exception, cancellationToken);
            }
        }
        finally
        {
            _pendingRequests.Remove(messageId, answer);
        }
    }

    /// <summary>
    /// Sends <c>start_listening</c>, once per connection. A request that fails closes the connection: the server may
    /// still send the snapshot and then events, which must not be applied without it.
    /// </summary>
    /// <exception cref="InvalidOperationException">The request was already sent on this connection.</exception>
    public async Task<T> StartListeningAsync<T>(Func<JsonElement, T> readNodes, CancellationToken cancellationToken)
    {
        if (Interlocked.Exchange(ref _listening, 1) != 0)
        {
            throw new InvalidOperationException("StartListeningAsync was already called on this connection. Connect again for a new snapshot.");
        }

        try
        {
            var nodes = await SendRequestAsync("start_listening", null, readNodes, cancellationToken).ConfigureAwait(false);
            _isListening = true;
            return nodes;
        }
        catch (Exception exception) when (exception is not ObjectDisposedException)
        {
            // Without effect when the connection already failed, for example with a send timeout.
            FailConnection(new WebSocketException("StartListeningAsync failed, so the connection was closed.", exception));
            throw;
        }
    }

    /// <summary>Throws when <see cref="StartListeningAsync{T}"/> has not completed on this connection.</summary>
    /// <param name="methodName">The method that requires it, which the exception names.</param>
    /// <exception cref="InvalidOperationException">The snapshot has not arrived.</exception>
    public void ThrowIfNotListening(string methodName)
    {
        if (!_isListening)
        {
            throw new InvalidOperationException($"{methodName} requires StartListeningAsync to have completed on this connection.");
        }
    }

    public ValueTask DisposeAsync()
    {
        lock (_disposeLock)
        {
            _disposeTask ??= DisposeCoreAsync();
            return new ValueTask(_disposeTask);
        }
    }

    private async Task DisposeCoreAsync()
    {
        await _disposeCancellation.CancelAsync().ConfigureAwait(false);
        await _receiveLoop.ConfigureAwait(false);
        _pendingRequests.FailAll(connectionError: null);
        _socket.Dispose();
        _disposeCancellation.Dispose();
    }

    /// <summary>Sends a message under the send lock; a send that takes longer than the request timeout fails the connection.</summary>
    private async Task SendAsync(string command, ReadOnlyMemory<byte> message, CancellationToken waitCancellationToken)
    {
        await _sendLock.WaitAsync(waitCancellationToken).ConfigureAwait(false);
        try
        {
            // Aborting the socket also disposes it, so a request that waited for the lock checks the state first.
            ThrowIfClosed();

            // Canceling a WebSocket send aborts the connection, so the caller's token never reaches the send. A send
            // that times out fails the connection first, so the timeout and not the aborted socket is its error.
            using var sendTimeout = new CancellationTokenSource(_requestTimeout, _timeProvider);
            Interlocked.Exchange(ref _sendInProgress, 1);

            // Disposing the registration before the lock is released waits for a running timeout callback.
            using (sendTimeout.Token.UnsafeRegister(static state => ((MatterServerConnection)state!).FailSendTimedOut(), this))
            {
                try
                {
                    await _socket.SendAsync(message, _disposeCancellation.Token).ConfigureAwait(false);
                }
                catch (Exception exception) when (exception is OperationCanceledException or WebSocketException or ObjectDisposedException && !_disposeCancellation.IsCancellationRequested)
                {
                    if (Interlocked.Exchange(ref _sendInProgress, 0) == 0)
                    {
                        throw new TimeoutException($"The Matter server did not accept '{command}' within {_requestTimeout}.");
                    }

                    // Whichever side records the failure first, this request fails with the connection error like the others.
                    FailConnection(new WebSocketException("Sending to the Matter server failed.", exception));
                    throw MatterServerPendingRequests.CreateClosedException(_connectionError);
                }
                finally
                {
                    Interlocked.Exchange(ref _sendInProgress, 0);
                }
            }
        }
        finally
        {
            _sendLock.Release();
        }
    }

    private async Task RunReceiveLoopAsync()
    {
        Exception error;
        try
        {
            while (true)
            {
                var message = await _socket.ReceiveAsync(_disposeCancellation.Token).ConfigureAwait(false);
                if (message is not { } received)
                {
                    error = new WebSocketException("The Matter server closed the connection.");
                    break;
                }

                if (!_messageHandler!.Handle(received))
                {
                    error = new WebSocketException("The Matter server shut down.");
                    break;
                }
            }
        }
        catch (Exception exception)
        {
            // An aborted socket, for example after a keep-alive timeout, ends the receive as a cancellation.
            error = exception is OperationCanceledException ? new WebSocketException("The connection to the Matter server was aborted.", exception) : exception;
        }

        if (_disposeCancellation.IsCancellationRequested)
        {
            // Disposing cancels the pending receive, which ends as a cancellation, an aborted socket or a close that raced it.
            _logger?.LogDebug(error, "The Matter server receive loop stopped.");
            return;
        }

        FailConnection(error);
        var connectionError = _connectionError!;

        // Debug only: the consumer receives the error through the events and the failed requests and reports it.
        _logger?.LogDebug(connectionError, "The connection to the Matter server was lost.");
        _handleConnectionLost(connectionError);
    }

    /// <summary>Fails the connection unless the send completed meanwhile or the connection is being disposed.</summary>
    private void FailSendTimedOut()
    {
        if (Interlocked.CompareExchange(ref _sendInProgress, 0, 1) == 1 && !_disposeCancellation.IsCancellationRequested)
        {
            FailConnection(new TimeoutException($"The Matter server did not accept a request within {_requestTimeout}."));
        }
    }

    /// <summary>Closes the connection with its first error; safe to call from any thread, and only the first call has an effect.</summary>
    private void FailConnection(Exception exception)
    {
        if (Interlocked.CompareExchange(ref _connectionError, exception, null) is null)
        {
            // The receive loop sees the aborted socket and reports the loss; it never touches the buffer afterwards.
            _socket.Abort();
            _pendingRequests.FailAll(exception);
        }
    }

    private static void CancelSource(object? source) => ((CancellationTokenSource)source!).Cancel();

    private void ThrowIfClosed()
    {
        ObjectDisposedException.ThrowIf(_disposeTask is not null, typeof(MatterServerController));
        if (_connectionError is { } connectionError)
        {
            throw MatterServerPendingRequests.CreateClosedException(connectionError);
        }
    }
}
