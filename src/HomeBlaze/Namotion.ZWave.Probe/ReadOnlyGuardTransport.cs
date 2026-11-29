using System.Collections.Frozen;
using Namotion.ZWave.CommandClasses;
using Namotion.ZWave.Transport;

namespace Namotion.ZWave.Probe;

/// <summary>A frame the probe sent to a device: SendData or RequestNodeInfo.</summary>
/// <param name="NodeId">The node the frame went to.</param>
/// <param name="Description">The function, or the command SendData carried with its bytes, such as "ManufacturerSpecificGet [7204]".</param>
internal sealed record SentFrame(byte NodeId, string Description);

/// <summary>
/// Opens the stream of another transport behind a filter that writes only what a read-only probe needs: acknowledgements,
/// the startup requests, GetNodeProtocolInfo, SendDataAbort, and, to the allowed nodes only, RequestNodeInfo and SendData
/// with a Get, No Operation, Supervision Report or Wake Up No More Information. Any other write throws without writing
/// anything, which fails the connection.
/// </summary>
internal sealed class ReadOnlyGuardTransport(IZWaveTransport inner, IReadOnlySet<byte> allowedNodeIds, Action<SentFrame> frameSent) : IZWaveTransport
{
    private const byte StartOfFrame = 0x01;
    private const byte Acknowledgement = 0x06;
    private const byte NegativeAcknowledgement = 0x15;
    private const byte Cancel = 0x18;
    private const byte RequestType = 0x00;
    private const int FrameOverhead = 5;

    private const byte SendData = 0x13;
    private const byte RequestNodeInfo = 0x60;

    private const byte MultiChannelCommandEncapsulation = 0x0D;
    private const byte MultiInstanceCommandEncapsulation = 0x06;
    private const byte Crc16Encapsulation = 0x01;
    private const byte SupervisionGet = 0x01;

    // The startup requests, GetNodeProtocolInfo and SendDataAbort, which the controller answers without sending anything.
    private static readonly FrozenSet<byte> ControllerFunctions = [0x02, 0x05, 0x07, 0x15, 0x16, 0x20, 0x41];

    public async ValueTask<Stream> OpenAsync(CancellationToken cancellationToken) =>
        new GuardStream(await inner.OpenAsync(cancellationToken).ConfigureAwait(false), this);

    public override string ToString() => inner.ToString() ?? nameof(ReadOnlyGuardTransport);

    // Throws InvalidOperationException for a write the probe must not make.
    private void Inspect(ReadOnlySpan<byte> bytes)
    {
        if (bytes is [Acknowledgement or NegativeAcknowledgement or Cancel])
        {
            return;
        }

        if (!IsWholeRequestFrame(bytes))
        {
            throw Blocked($"a write that is not one whole request frame ({Convert.ToHexString(bytes)})");
        }

        var function = bytes[3];
        var payload = bytes[4..^1];
        if (ControllerFunctions.Contains(function))
        {
            return;
        }

        frameSent(InspectDeviceFrame(function, payload));
    }

    private SentFrame InspectDeviceFrame(byte function, ReadOnlySpan<byte> payload)
    {
        if (function == RequestNodeInfo && payload.Length >= 1)
        {
            return new SentFrame(RequireAllowed(payload[0], "RequestNodeInfo"), "RequestNodeInfo");
        }

        if (function == SendData && payload.Length >= 2 && payload.Length >= payload[1] + 2)
        {
            var command = payload.Slice(2, payload[1]);
            var description = Describe(command)
                ?? throw Blocked($"SendData to node {payload[0]} with a command that is not read-only ({Convert.ToHexString(command)})");
            return new SentFrame(RequireAllowed(payload[0], description), description);
        }

        throw Blocked($"the function 0x{function:X2} ({Convert.ToHexString(payload)})");
    }

    private static bool IsWholeRequestFrame(ReadOnlySpan<byte> bytes) =>
        bytes.Length >= FrameOverhead && bytes[0] == StartOfFrame && bytes[1] == bytes.Length - 2 && bytes[2] == RequestType;

    private byte RequireAllowed(byte nodeId, string description) =>
        allowedNodeIds.Contains(nodeId) ? nodeId : throw Blocked($"{description} to node {nodeId}, which is not to be interviewed");

    // The name of the read-only command, with its endpoint, or null for any other command.
    private static string? Describe(ReadOnlySpan<byte> command)
    {
        if (command is [(byte)ZWaveCommandClassId.NoOperation])
        {
            return "NoOperation";
        }

        string? endpoint = null;
        var isSupervised = false;
        while (true)
        {
            switch (command)
            {
                case [(byte)ZWaveCommandClassId.MultiChannel, MultiChannelCommandEncapsulation, _, var index, _, _, ..]:
                    endpoint = $"endpoint {index}";
                    command = command[4..];
                    continue;
                case [(byte)ZWaveCommandClassId.MultiChannel, MultiInstanceCommandEncapsulation, var instance, _, _, ..]:
                    endpoint = $"instance {instance}";
                    command = command[3..];
                    continue;
                case [(byte)ZWaveCommandClassId.Crc16Encap, Crc16Encapsulation, _, _, _, _, ..]:
                    command = command[2..^2];
                    continue;
                case [(byte)ZWaveCommandClassId.Supervision, SupervisionGet, _, _, _, _, ..]:
                    isSupervised = true;
                    command = command[4..];
                    continue;
            }

            var decoded = ZWaveCommandDecoder.Decode(command);
            if (!IsReadOnly(decoded))
            {
                return null;
            }

            var name = decoded.GetType().Name;
            return $"{(isSupervised ? "supervised " : "")}{(endpoint is null ? "" : endpoint + " ")}{name} [{Convert.ToHexString(command)}]";
        }
    }

    private static bool IsReadOnly(IZWaveCommand command)
    {
        if (command is SupervisionReport or WakeUpNoMoreInformation)
        {
            return true;
        }

        var name = command.GetType().Name;
        return command is not UnknownCommand && (name.EndsWith("Get", StringComparison.Ordinal) || name.Contains("SupportedGet", StringComparison.Ordinal));
    }

    private static InvalidOperationException Blocked(string what) =>
        new($"The read-only probe blocked {what}; nothing was written.");

    private sealed class GuardStream(Stream stream, ReadOnlyGuardTransport transport) : Stream
    {
        public override bool CanRead => stream.CanRead;

        public override bool CanWrite => stream.CanWrite;

        public override bool CanSeek => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count) => stream.Read(buffer, offset, count);

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            stream.ReadAsync(buffer, cancellationToken);

        public override void Write(byte[] buffer, int offset, int count)
        {
            transport.Inspect(buffer.AsSpan(offset, count));
            stream.Write(buffer, offset, count);
        }

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            transport.Inspect(buffer.Span);
            return stream.WriteAsync(buffer, cancellationToken);
        }

        public override void Flush() => stream.Flush();

        public override Task FlushAsync(CancellationToken cancellationToken) => stream.FlushAsync(cancellationToken);

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                stream.Dispose();
            }

            base.Dispose(disposing);
        }

        public override async ValueTask DisposeAsync()
        {
            await stream.DisposeAsync().ConfigureAwait(false);
            await base.DisposeAsync().ConfigureAwait(false);
        }
    }
}
