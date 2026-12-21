using System.Text;

namespace Namotion.Devices.Nut.Protocol;

/// <summary>
/// Speaks the read-only part of the NUT line protocol over a connected stream. Requests are sequential: a call must
/// complete before the next one starts. Every request is bounded by the request timeout. The client owns the stream
/// and disposes it. After an exception, such as a timeout, a cancellation or a protocol error, the client is out of
/// sync with the server and must be discarded, never reused; only a <see cref="NutException"/> that
/// <see cref="ListVariablesAsync"/> throws for the <c>ERR</c> reply of a UPS leaves it usable. A reply that exceeds
/// <see cref="MaxLineLength"/>, <see cref="MaxReplyLength"/>, <see cref="MaxUpsCount"/> or <see cref="MaxVariableCount"/>,
/// or lists a UPS name longer than <see cref="NutLineParser.MaxTextLength"/>, throws <see cref="NutProtocolException"/>.
/// </summary>
internal sealed class NutClient(Stream stream, TimeProvider timeProvider, TimeSpan requestTimeout) : IAsyncDisposable
{
    internal const int MaxLineLength = 64 * 1024;
    internal const int MaxReplyLength = 1024 * 1024;
    internal const int MaxUpsCount = 64;
    internal const int MaxVariableCount = 1024;

    private readonly byte[] _buffer = new byte[4096];
    private readonly MemoryStream _line = new();
    private int _bufferStart;
    private int _bufferEnd;
    private int _replyLength;

    public Task<IReadOnlyList<NutUpsEntry>> ListUpsAsync(CancellationToken cancellationToken)
    {
        return RequestAsync("LIST UPS", async token =>
        {
            await ExpectAsync(["BEGIN", "LIST", "UPS"], token);

            var entries = new List<NutUpsEntry>();
            while (true)
            {
                var tokens = await ReadTokensAsync(token);
                switch (tokens)
                {
                    case ["UPS", var name, var description]:
                        if (entries.Count == MaxUpsCount)
                        {
                            throw new NutProtocolException($"The NUT server listed more than {MaxUpsCount} UPS.");
                        }

                        if (name.Length > NutLineParser.MaxTextLength)
                        {
                            throw new NutProtocolException($"The NUT server listed a UPS name longer than {NutLineParser.MaxTextLength} characters.");
                        }

                        entries.Add(new NutUpsEntry(name, description));
                        break;
                    case ["END", "LIST", "UPS"]:
                        return (IReadOnlyList<NutUpsEntry>)entries;
                    default:
                        throw Unexpected(tokens);
                }
            }
        }, cancellationToken);
    }

    public Task<IReadOnlyDictionary<string, string>> ListVariablesAsync(string upsName, CancellationToken cancellationToken)
    {
        return RequestAsync($"LIST VAR {NutLineParser.Quote(upsName)}", async token =>
        {
            await ExpectAsync(["BEGIN", "LIST", "VAR", upsName], token);

            var variables = new Dictionary<string, string>();
            while (true)
            {
                var tokens = await ReadTokensAsync(token);
                switch (tokens)
                {
                    case ["VAR", _, var name, var value]:
                        variables[name] = value;
                        if (variables.Count > MaxVariableCount)
                        {
                            throw new NutProtocolException($"The NUT server listed more than {MaxVariableCount} variables for a UPS.");
                        }

                        break;
                    case ["END", "LIST", "VAR", _]:
                        return (IReadOnlyDictionary<string, string>)variables;
                    default:
                        throw Unexpected(tokens);
                }
            }
        }, cancellationToken);
    }

    /// <summary>
    /// Sends <c>LOGOUT</c>. Whatever the server answers, a connection it has already closed, or a canceled token counts as done.
    /// </summary>
    public async Task LogoutAsync(CancellationToken cancellationToken)
    {
        try
        {
            await RequestAsync("LOGOUT", async token =>
            {
                await ReadLineAsync(token);
                return true;
            }, cancellationToken);
        }
        catch (Exception exception) when (exception is IOException or ObjectDisposedException or TimeoutException or OperationCanceledException)
        {
            // The connection is going away anyway.
        }
    }

    public ValueTask DisposeAsync()
    {
        _line.Dispose();
        return stream.DisposeAsync();
    }

    private async Task ExpectAsync(string[] expected, CancellationToken cancellationToken)
    {
        var tokens = await ReadTokensAsync(cancellationToken);
        if (!tokens.SequenceEqual(expected))
        {
            throw Unexpected(tokens);
        }
    }

    private async Task<T> RequestAsync<T>(string command, Func<CancellationToken, Task<T>> readReply, CancellationToken cancellationToken)
    {
        using var timeout = new CancellationTokenSource(requestTimeout, timeProvider);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
        _replyLength = 0;
        try
        {
            await stream.WriteAsync(Encoding.UTF8.GetBytes(command + "\n"), linked.Token);
            await stream.FlushAsync(linked.Token);
            return await readReply(linked.Token);
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException($"The NUT server did not answer '{command.Split(' ')[0]}' within {requestTimeout}.");
        }
    }

    /// <summary>
    /// Reads a line and splits it. An <c>ERR</c> reply throws <see cref="NutException"/> here, so that every request
    /// handles it the same way.
    /// </summary>
    private async Task<IReadOnlyList<string>> ReadTokensAsync(CancellationToken cancellationToken)
    {
        var tokens = NutLineParser.Split(await ReadLineAsync(cancellationToken));
        if (tokens is ["ERR", ..])
        {
            throw new NutException(tokens.Count > 1 ? NutLineParser.Truncate(tokens[1]) : "UNKNOWN");
        }

        return tokens;
    }

    private async Task<string> ReadLineAsync(CancellationToken cancellationToken)
    {
        _line.SetLength(0);
        while (true)
        {
            if (_bufferStart == _bufferEnd)
            {
                _bufferStart = 0;
                _bufferEnd = await stream.ReadAsync(_buffer, cancellationToken);
                if (_bufferEnd == 0)
                {
                    throw new NutProtocolException("The NUT server closed the connection before the reply was complete.");
                }
            }

            var chunk = _buffer.AsSpan(_bufferStart, _bufferEnd - _bufferStart);
            var newline = chunk.IndexOf((byte)'\n');
            var length = newline < 0 ? chunk.Length : newline;
            if (_line.Length + length > MaxLineLength + 1)
            {
                throw new NutProtocolException($"A line of the NUT reply is longer than {MaxLineLength} bytes.");
            }

            _line.Write(chunk[..length]);
            if (newline >= 0)
            {
                _bufferStart += newline + 1;
                break;
            }

            _bufferStart = _bufferEnd;
        }

        return DecodeLine();
    }

    /// <summary>
    /// Decodes the complete line in <see cref="_line"/> and counts it towards <see cref="MaxReplyLength"/>.
    /// </summary>
    private string DecodeLine()
    {
        _replyLength += (int)_line.Length + 1;
        if (_replyLength > MaxReplyLength)
        {
            throw new NutProtocolException($"The NUT reply is longer than {MaxReplyLength} bytes.");
        }

        var bytes = _line.GetBuffer().AsSpan(0, (int)_line.Length);
        if (bytes is [.., (byte)'\r'])
        {
            bytes = bytes[..^1];
        }

        if (bytes.Length > MaxLineLength)
        {
            throw new NutProtocolException($"A line of the NUT reply is longer than {MaxLineLength} bytes.");
        }

        return Encoding.UTF8.GetString(bytes);
    }

    private static NutProtocolException Unexpected(IReadOnlyList<string> tokens)
    {
        return new NutProtocolException($"Unexpected NUT reply '{(tokens.Count > 0 ? NutLineParser.Truncate(tokens[0]) : string.Empty)}'.");
    }
}
