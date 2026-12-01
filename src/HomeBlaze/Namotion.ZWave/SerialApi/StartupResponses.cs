using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Text;

namespace Namotion.ZWave.SerialApi;

internal static class StartupResponses
{
    private const int FunctionBitmaskLength = 32;

    // 232 nodes, the most a network without Long Range has.
    private const int NodeBitmaskMaximumLength = 29;

    public static (string LibraryVersion, ZWaveLibraryType LibraryType) ParseControllerVersion(byte[] payload)
    {
        if (payload.Length < 2)
        {
            throw Invalid("GetControllerVersion");
        }

        // The library type is the last byte; the version before it may fill its 12 bytes without a terminator.
        var version = payload.AsSpan(0, payload.Length - 1);
        var terminator = version.IndexOf((byte)0);
        return (Encoding.ASCII.GetString(terminator < 0 ? version : version[..terminator]), (ZWaveLibraryType)payload[^1]);
    }

    public static (uint HomeId, byte OwnNodeId) ParseControllerId(byte[] payload)
    {
        if (payload.Length < 5)
        {
            throw Invalid("GetControllerId");
        }

        var homeId = BinaryPrimitives.ReadUInt32BigEndian(payload);
        if (payload.Length != 6)
        {
            return (homeId, payload[4]);
        }

        // A 700 or 800-series controller in 16-bit node ID mode (Long Range).
        var ownNodeId = BinaryPrimitives.ReadUInt16BigEndian(payload.AsSpan(4));
        if (ownNodeId > byte.MaxValue)
        {
            throw new ZWaveException($"The Z-Wave controller has node ID {ownNodeId}; 16-bit node IDs are not supported yet.");
        }

        return (homeId, (byte)ownNodeId);
    }

    public static SerialApiCapabilities ParseSerialApiCapabilities(byte[] payload)
    {
        if (payload.Length < 8 + FunctionBitmaskLength)
        {
            throw Invalid("GetSerialApiCapabilities");
        }

        return new SerialApiCapabilities(
            $"{payload[0]}.{payload[1]}",
            BinaryPrimitives.ReadUInt16BigEndian(payload.AsSpan(2)),
            BinaryPrimitives.ReadUInt16BigEndian(payload.AsSpan(4)),
            BinaryPrimitives.ReadUInt16BigEndian(payload.AsSpan(6)),
            [.. payload.AsSpan(8, FunctionBitmaskLength)]);
    }

    public static byte[] ParseNodeIds(byte[] payload)
    {
        if (payload.Length < 3 || payload[2] > NodeBitmaskMaximumLength || payload.Length < 3 + payload[2])
        {
            throw Invalid("GetSerialApiInitData");
        }

        var bitmask = payload.AsSpan(3, payload[2]);
        var nodeIds = new List<byte>();
        for (var index = 0; index < bitmask.Length; index++)
        {
            for (var bit = 0; bit < 8; bit++)
            {
                if ((bitmask[index] & (1 << bit)) != 0)
                {
                    nodeIds.Add((byte)(index * 8 + bit + 1));
                }
            }
        }

        return nodeIds.ToArray();
    }

    public static ZWaveControllerCapabilities ParseControllerCapabilities(byte[] payload)
    {
        if (payload.Length < 1)
        {
            throw Invalid("GetControllerCapabilities");
        }

        return (ZWaveControllerCapabilities)payload[0];
    }

    private static ZWaveException Invalid(string function) =>
        new($"The Z-Wave controller sent an invalid response to {function}.");
}

/// <summary>The identity of the controller's firmware, and the functions it lists: bit n of the mask is function n + 1.</summary>
internal sealed record SerialApiCapabilities(string Version, ushort ManufacturerId, ushort ProductType, ushort ProductId, ImmutableArray<byte> FunctionBitmask)
{
    /// <summary>Whether the firmware lists the function, which does not say that it works.</summary>
    public bool Supports(byte function) => function != 0 && (FunctionBitmask[(function - 1) / 8] & (1 << ((function - 1) % 8))) != 0;
}
