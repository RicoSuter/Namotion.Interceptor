using System.Buffers;
using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace Namotion.Devices.Matter.ThreadNetwork;

/// <summary>
/// The active operational dataset of a Thread network. It holds the network's keys, so it is not a record, whose text
/// form would show them: never log it and never put it into state or an exception.
/// </summary>
internal sealed class ThreadDataset
{
    /// <summary>The start of the IDs of the Matter server's Thread entries that HomeBlaze writes.</summary>
    private const string EntryIdPrefix = "homeblaze-thread-";

    private const int MaxLength = 254;
    private const int ExtendedPanIdLength = 8;
    private const int NetworkKeyLength = 16;
    private const int MaxNetworkNameLength = 16;

    private const int PanIdLength = 2;

    private ThreadDataset(string hex, string networkName, string extendedPanId, ushort? panId)
    {
        Hex = hex;
        NetworkName = networkName;
        ExtendedPanId = extendedPanId;
        PanId = panId;
    }

    /// <summary>Gets the dataset as hex TLVs, which hold the network's keys.</summary>
    public string Hex { get; }

    /// <summary>Gets the network name, which is public.</summary>
    public string NetworkName { get; }

    /// <summary>Gets the extended PAN ID as 16 upper-case hex digits, which is public.</summary>
    public string ExtendedPanId { get; }

    /// <summary>Gets the PAN ID, which is public, or null when the dataset has none.</summary>
    public ushort? PanId { get; }

    /// <summary>
    /// Gets the ID of the Matter server's Thread entry for this network: one per extended PAN ID, so an entry of
    /// another network is never replaced.
    /// </summary>
    public string EntryId => EntryIdPrefix + ExtendedPanId.ToLowerInvariant();

    /// <summary>
    /// Reads a dataset from hex TLVs, or returns null when the text is not one or lacks the network name, the extended
    /// PAN ID or the network key.
    /// </summary>
    public static ThreadDataset? TryParse(string text)
    {
        Span<byte> buffer = stackalloc byte[MaxLength];
        if (Convert.FromHexString(text, buffer, out _, out var length) != OperationStatus.Done)
        {
            return null;
        }

        string? networkName = null;
        string? extendedPanId = null;
        ushort? panId = null;
        var hasNetworkKey = false;
        ReadOnlySpan<byte> rest = buffer[..length];
        while (rest.Length > 0)
        {
            if (rest.Length < 2 || rest.Length < 2 + rest[1])
            {
                return null;
            }

            var value = rest.Slice(2, rest[1]);
            switch (rest[0])
            {
                case 1 when value.Length == PanIdLength:
                    panId = BinaryPrimitives.ReadUInt16BigEndian(value);
                    break;
                case 2 when value.Length == ExtendedPanIdLength:
                    extendedPanId = Convert.ToHexString(value);
                    break;
                case 3 when value.Length is > 0 and <= MaxNetworkNameLength:
                    networkName = Encoding.UTF8.GetString(value);
                    break;
                case 5:
                    hasNetworkKey = value.Length == NetworkKeyLength;
                    break;
            }

            rest = rest[(2 + value.Length)..];
        }

        return networkName is not null && extendedPanId is not null && hasNetworkKey
            ? new ThreadDataset(text, networkName, extendedPanId, panId)
            : null;
    }

    /// <summary>Gets a hash that tells whether the dataset changed, so that its keys need not be kept.</summary>
    public string ComputeHash() => Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(Hex.ToUpperInvariant())));
}
