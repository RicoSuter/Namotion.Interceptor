using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Reactive.Disposables;
using FluentModbus;

namespace Namotion.Devices.SunSpec.Tests.Testing;

/// <summary>
/// In-process Modbus TCP server serving a SunSpec chain per unit ID. Reads outside a unit's chain are rejected with
/// "illegal data address", like on a real device.
/// </summary>
internal sealed class SunSpecTestServer : IDisposable
{
    private readonly byte[] _unitIds;
    private readonly Lock _stateLock = new();
    private readonly Dictionary<byte, (int Start, int End)> _ranges = [];
    private readonly Dictionary<byte, ModbusExceptionCode> _unitExceptions = [];
    private readonly Dictionary<byte, List<(int Start, int End)>> _allowedRanges = [];
    private readonly Dictionary<byte, List<(int Start, int End, int MinimumQuantity)>> _silentRanges = [];
    private readonly Dictionary<byte, List<(int Start, int End)>> _droppedRanges = [];
    private readonly Dictionary<byte, List<(int Start, int End, int MinimumQuantity)>> _busyRanges = [];
    private readonly ConcurrentQueue<(byte UnitId, int Address, int Quantity)> _requests = new();
    private TaskCompletionSource _silenceReleased = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private ModbusTcpServer? _server;

    public SunSpecTestServer(params byte[] unitIds)
    {
        // Single-unit mode answers only unit 0, so the server always runs with explicit units.
        _unitIds = unitIds.Length == 0 ? [1] : unitIds;
        Port = GetFreeTcpPort();
    }

    public int Port { get; }

    /// <summary>
    /// Gets how long a read of a silent range waits before it is answered with "illegal data address", which the
    /// client has stopped waiting for by then.
    /// </summary>
    public TimeSpan SilenceDuration
    {
        get;
        init
        {
            // FluentModbus closes connections idle for a minute and waits for their request handlers, so a longer wait would deadlock.
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(value, TimeSpan.FromMinutes(1));
            field = value;
        }
    } = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Gets every read request received, in order.
    /// </summary>
    public IReadOnlyCollection<(byte UnitId, int Address, int Quantity)> Requests => _requests;

    public int ConnectionCount => _server?.ConnectionCount ?? 0;

    /// <summary>
    /// Writes the chains, then starts listening, so a client never sees a unit without its chain.
    /// </summary>
    public void Start(params (byte UnitId, SunSpecTestChain Chain)[] chains)
    {
        var server = new ModbusTcpServer(true);
        foreach (var unitId in _unitIds)
        {
            server.AddUnit(unitId);
        }

        var silenceReleased = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _silenceReleased = silenceReleased;
        server.RequestValidator = (unitId, functionCode, address, quantity) =>
            ValidateRequest(server, silenceReleased, unitId, functionCode, address, quantity);
        lock (_stateLock)
        {
            // The ranges of a previous run would make the fresh server accept reads of units without a chain.
            _ranges.Clear();
        }

        _server = server;
        foreach (var (unitId, chain) in chains)
        {
            WriteChain(chain, unitId);
        }

        server.Start(new IPEndPoint(IPAddress.Loopback, Port));
    }

    /// <summary>
    /// Stops the server; the connected clients lose their connection. Safe to call more than once.
    /// </summary>
    public void Stop()
    {
        // A stalled request handler returns before the server stops.
        _silenceReleased.TrySetResult();
        var server = _server;
        _server = null;
        if (server is not null)
        {
            // FluentModbus enumerates its request handlers without the lock while its cleanup removes closed ones under
            // it, which throws when a client disconnected shortly before; a repeated stop is harmless and finishes the job.
            for (var attempt = 1; attempt <= 3; attempt++)
            {
                try
                {
                    server.Stop();
                    break;
                }
                catch (InvalidOperationException) when (attempt < 3)
                {
                    Thread.Yield();
                }
            }

            server.Dispose();
        }
    }

    /// <summary>
    /// Writes a chain to a unit, replacing its previous chain.
    /// </summary>
    public void WriteChain(SunSpecTestChain chain, byte unitId = 1)
    {
        var registers = chain.Build();
        var server = GetServer();
        lock (server.Lock)
        {
            var holdingRegisters = server.GetHoldingRegisters(unitId);
            lock (_stateLock)
            {
                if (_ranges.TryGetValue(unitId, out var previous))
                {
                    holdingRegisters[previous.Start..previous.End].Clear();
                }

                _ranges[unitId] = (chain.MarkerAddress, chain.MarkerAddress + registers.Length);
            }

            for (var index = 0; index < registers.Length; index++)
            {
                holdingRegisters.SetBigEndian(chain.MarkerAddress + index, registers[index]);
            }
        }
    }

    /// <summary>
    /// Writes consecutive registers in one step, so a poll sees all or none of them.
    /// </summary>
    public void WriteRegisters(int address, IReadOnlyList<ushort> values, byte unitId = 1)
    {
        var server = GetServer();
        lock (server.Lock)
        {
            var holdingRegisters = server.GetHoldingRegisters(unitId);
            for (var index = 0; index < values.Count; index++)
            {
                holdingRegisters.SetBigEndian(address + index, values[index]);
            }
        }
    }

    /// <summary>
    /// Answers every request to a unit with <paramref name="exceptionCode"/>, such as a gateway error.
    /// </summary>
    public void SetUnitException(byte unitId, ModbusExceptionCode exceptionCode)
    {
        lock (_stateLock)
        {
            _unitExceptions[unitId] = exceptionCode;
        }
    }

    /// <summary>
    /// Answers reads inside [<paramref name="start"/>, <paramref name="end"/>) of a unit, in addition to its chain.
    /// </summary>
    public void AllowRange(int start, int end, byte unitId = 1)
    {
        lock (_stateLock)
        {
            GetOrAdd(_allowedRanges, unitId).Add((start, end));
        }
    }

    /// <summary>
    /// Leaves reads of at least <paramref name="minimumQuantity"/> registers overlapping [<paramref name="start"/>,
    /// <paramref name="end"/>) of a unit unanswered, like a device whose Modbus service stalls, or one that stalls only
    /// on long requests.
    /// </summary>
    public void SetSilentRange(int start, int end, byte unitId = 1, int minimumQuantity = 1)
    {
        lock (_stateLock)
        {
            if (!_silentRanges.TryGetValue(unitId, out var list))
            {
                list = [];
                _silentRanges[unitId] = list;
            }

            list.Add((start, end, minimumQuantity));
        }
    }

    /// <summary>
    /// Answers the silent ranges of a unit again. A read that is already waiting stays unanswered.
    /// </summary>
    public void ClearSilentRanges(byte unitId = 1)
    {
        lock (_stateLock)
        {
            _silentRanges.Remove(unitId);
        }
    }

    /// <summary>
    /// Answers reads of at least <paramref name="minimumQuantity"/> registers overlapping [<paramref name="start"/>,
    /// <paramref name="end"/>) of a unit with exception 6 (server busy), like a device that is busy with something else.
    /// </summary>
    public void SetBusyRange(int start, int end, byte unitId = 1, int minimumQuantity = 1)
    {
        lock (_stateLock)
        {
            if (!_busyRanges.TryGetValue(unitId, out var list))
            {
                list = [];
                _busyRanges[unitId] = list;
            }

            list.Add((start, end, minimumQuantity));
        }
    }

    /// <summary>
    /// Answers the busy ranges of a unit normally again.
    /// </summary>
    public void ClearBusyRanges(byte unitId = 1)
    {
        lock (_stateLock)
        {
            _busyRanges.Remove(unitId);
        }
    }

    /// <summary>
    /// Closes the connection on a read overlapping [<paramref name="start"/>, <paramref name="end"/>) of a unit,
    /// without an answer, like a device that resets the connection.
    /// </summary>
    public void SetDroppedRange(int start, int end, byte unitId = 1)
    {
        lock (_stateLock)
        {
            GetOrAdd(_droppedRanges, unitId).Add((start, end));
        }
    }

    /// <summary>
    /// Occupies the port of the stopped server with a listener that never accepts and whose queue is full, so a connect
    /// is neither accepted nor refused and times out, like a device that does not answer at all. Dispose the result
    /// before <see cref="Start"/>.
    /// </summary>
    /// <remarks>
    /// Linux and macOS drop connection requests to a full queue; Windows refuses them, so there the client sees a
    /// refused connection instead of a timeout.
    /// </remarks>
    public async Task<IDisposable> StallConnectsAsync()
    {
        var endpoint = new IPEndPoint(IPAddress.Loopback, Port);
        var sockets = new List<Socket>();
        var listener = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        sockets.Add(listener);
        try
        {
            listener.Bind(endpoint);
            listener.Listen(1);

            // The kernel completes a few connections without an accept; the first one that does not complete shows the queue is full.
            for (var attempt = 0; attempt < 100; attempt++)
            {
                var client = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
                sockets.Add(client);
                using var timeout = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));
                try
                {
                    await client.ConnectAsync(endpoint, timeout.Token);
                }
                catch (OperationCanceledException) when (timeout.IsCancellationRequested)
                {
                    return Disposable.Create(() => sockets.ForEach(socket => socket.Dispose()));
                }
            }

            throw new InvalidOperationException("The connection queue of the stalling listener did not fill up.");
        }
        catch
        {
            sockets.ForEach(socket => socket.Dispose());
            throw;
        }
    }

    public void Dispose() => Stop();

    private static List<(int Start, int End)> GetOrAdd(Dictionary<byte, List<(int Start, int End)>> ranges, byte unitId)
    {
        if (!ranges.TryGetValue(unitId, out var list))
        {
            list = [];
            ranges[unitId] = list;
        }

        return list;
    }

    private static bool Overlaps(Dictionary<byte, List<(int Start, int End)>> ranges, byte unitId, int address, int quantity)
        => ranges.TryGetValue(unitId, out var list) && list.Exists(range => address < range.End && address + quantity > range.Start);

    private static bool Overlaps(Dictionary<byte, List<(int Start, int End, int MinimumQuantity)>> ranges, byte unitId, int address, int quantity)
        => ranges.TryGetValue(unitId, out var list) &&
           list.Exists(range => quantity >= range.MinimumQuantity && address < range.End && address + quantity > range.Start);

    private ModbusTcpServer GetServer() => _server ?? throw new InvalidOperationException("The test server is not started.");

    private ModbusExceptionCode ValidateRequest(ModbusTcpServer server, TaskCompletionSource silenceReleased, byte unitId, ModbusFunctionCode functionCode, ushort address, ushort quantity)
    {
        if (functionCode != ModbusFunctionCode.ReadHoldingRegisters)
        {
            return ModbusExceptionCode.IllegalFunction;
        }

        _requests.Enqueue((unitId, address, quantity));
        bool isSilent;
        lock (_stateLock)
        {
            if (_unitExceptions.TryGetValue(unitId, out var exceptionCode))
            {
                return exceptionCode;
            }

            if (Overlaps(_droppedRanges, unitId, address, quantity))
            {
                // FluentModbus closes the connection when a request handler throws, before it writes a response.
                throw new IOException("The test server drops the connection.");
            }

            if (Overlaps(_busyRanges, unitId, address, quantity))
            {
                return ModbusExceptionCode.ServerDeviceBusy;
            }

            isSilent = Overlaps(_silentRanges, unitId, address, quantity);
        }

        if (isSilent)
        {
            WaitSilently(server, silenceReleased);
            return ModbusExceptionCode.IllegalDataAddress;
        }

        lock (_stateLock)
        {
            var isInChain = _ranges.TryGetValue(unitId, out var range) && address >= range.Start && address + quantity <= range.End;
            var isAllowed = _allowedRanges.TryGetValue(unitId, out var allowed) &&
                            allowed.Exists(candidate => address >= candidate.Start && address + quantity <= candidate.End);
            return isInChain || isAllowed ? ModbusExceptionCode.OK : ModbusExceptionCode.IllegalDataAddress;
        }
    }

    // Simulates a stalled device; the wait is bounded and released when the server stops.
    // FluentModbus validates under the server-wide lock, which would stall the other connections too.
    private void WaitSilently(ModbusTcpServer server, TaskCompletionSource silenceReleased)
    {
        var serverLock = server.Lock;
        var heldCount = 0;
        while (Monitor.IsEntered(serverLock))
        {
            Monitor.Exit(serverLock);
            heldCount++;
        }

        try
        {
            silenceReleased.Task.Wait(SilenceDuration);
        }
        finally
        {
            for (; heldCount > 0; heldCount--)
            {
                Monitor.Enter(serverLock);
            }
        }
    }

    private static int GetFreeTcpPort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }
}
