using System.Collections.Immutable;

namespace Namotion.Devices.SunSpec.Discovery;

/// <summary>
/// Reads <paramref name="count"/> holding registers at <paramref name="address"/>, or returns <c>null</c> when the
/// device permanently rejects the request (Modbus exception codes 1 to 3). Throws <see cref="InvalidDataException"/>
/// for a reply that does not fit the request.
/// </summary>
internal delegate Task<ushort[]?> SunSpecRegisterReader(int address, int count, CancellationToken cancellationToken);

/// <summary>
/// One model of a chain with all its registers, starting with the ID and length registers.
/// </summary>
internal sealed record SunSpecChainEntry(int ModelId, int Address, int Length, ushort[] Registers);

/// <summary>
/// The model chain of one unit.
/// </summary>
internal sealed record SunSpecChain(int MarkerAddress, IReadOnlyList<SunSpecChainEntry> Models)
{
    /// <summary>
    /// Gets the manufacturer and model from the Common model the chain starts with, or <c>null</c> without one.
    /// </summary>
    public (string? Manufacturer, string? Model) GetCommonIdentity() => SunSpecCommonIdentity.Read(this);
}

/// <summary>
/// Searches the "SunS" marker at the addresses the SunSpec specification allows and walks the model chain behind it.
/// The walk reads the registers of each model and the header after it, and appends that header to the last body read
/// when the read stays within <see cref="MaximumRegistersPerRead"/>, so it takes about one request per model.
/// </summary>
internal static class SunSpecChainReader
{
    /// <summary>
    /// The maximum number of models in one chain; more means the chain is malformed.
    /// </summary>
    public const int MaximumModelCount = 500;

    /// <summary>The Modbus limit of registers per read request.</summary>
    public const int MaximumRegistersPerRead = 125;

    /// <summary>The number of addressable registers, 0 to 65535.</summary>
    public const int AddressCount = 65536;

    private const ushort EndModelId = 0xFFFF;

    /// <summary>
    /// The addresses the SunSpec specification allows for the marker, in the order they are read.
    /// </summary>
    internal static readonly ImmutableArray<int> MarkerAddresses = [40000, 50000, 0];

    /// <summary>
    /// The maximum number of registers from the marker to the end of the header read after the last model of a chain, so
    /// a chain at 0 or 40000 is never read at the next marker address, and a chain at 50000 stays inside the address space.
    /// </summary>
    private const int MaximumChainSpan = 10000;

    /// <summary>
    /// Reads the marker at each of <see cref="MarkerAddresses"/> until one holds it, and reads the chain behind it. The
    /// search moves on only when the device rejects a marker read or answers it with registers that are neither the
    /// marker nor all 0 or all 0xFFFF. It ends without a chain at an address that answers all 0 or all 0xFFFF, or a
    /// reply that does not fit. Any other exception of a marker read propagates.
    /// </summary>
    /// <exception cref="InvalidDataException">
    /// The chain is malformed: a model ends so far past the marker that the header read after it would end more than
    /// <see cref="MaximumChainSpan"/> registers past the marker, it has
    /// more than <see cref="MaximumModelCount"/> models, has a model with ID 0, or a read inside it is rejected or
    /// returns the wrong number of registers. A rejected read of a model's ID and length registers is accepted when the
    /// ID register alone holds the end model ID.
    /// </exception>
    public static async Task<SunSpecMarkerSearchResult> ReadAsync(SunSpecRegisterReader read, CancellationToken cancellationToken)
    {
        var isEveryReadRejected = true;
        foreach (var markerAddress in MarkerAddresses)
        {
            ushort[]? marker;
            try
            {
                marker = await read(markerAddress, 2, cancellationToken).ConfigureAwait(false);
                if (marker is null)
                {
                    // Unsupported registers, so the marker may sit at the next address.
                    continue;
                }

                EnsureCount(marker, markerAddress, 2);
            }
            catch (InvalidDataException exception)
            {
                // The device answered, so reading other addresses could hit registers it does not support.
                return new SunSpecMarkerSearchResult(null, markerAddress, false, exception);
            }

            if (marker is [0x5375, 0x6E53])
            {
                var models = await ReadModelsAsync(read, markerAddress, cancellationToken).ConfigureAwait(false);
                return new SunSpecMarkerSearchResult(new SunSpecChain(markerAddress, models), null, false);
            }

            // Devices answer registers that are unmapped or not ready with all 0 or all 0xFFFF, also a restarting device
            // at its real marker address, so reading on could hit addresses it does not support.
            if (marker is [0, 0] or [0xFFFF, 0xFFFF])
            {
                return new SunSpecMarkerSearchResult(null, markerAddress, false);
            }

            // Other data, such as another register map at 40000.
            isEveryReadRejected = false;
        }

        return new SunSpecMarkerSearchResult(null, null, isEveryReadRejected);
    }

    // Every model advances the address by at least its two header registers and the next header read must end within
    // the maximum span, so the walk terminates and the total allocation is bounded by the span. The last body chunk
    // carries the next header when it has room for it, so the registers read are the same as with separate header reads.
    private static async Task<IReadOnlyList<SunSpecChainEntry>> ReadModelsAsync(SunSpecRegisterReader read, int markerAddress, CancellationToken cancellationToken)
    {
        var models = new List<SunSpecChainEntry>();
        var canCombine = true;
        var address = markerAddress + 2;
        var header = await ReadHeaderAsync(read, address, cancellationToken).ConfigureAwait(false);
        while (true)
        {
            if (header is null || header[0] == EndModelId)
            {
                return models;
            }

            // No model has ID 0; a device that is still starting may answer with zeros, so the walk stops here
            // instead of reading on through registers that belong to nothing.
            if (header[0] == 0)
            {
                throw new InvalidDataException($"The model chain has a model with ID 0 at {address}.");
            }

            if (models.Count == MaximumModelCount)
            {
                throw new InvalidDataException($"The model chain has more than {MaximumModelCount} models.");
            }

            var length = header[1];
            var end = address + 2 + length;

            // Counts the ID and length registers read at the end of this model.
            if (end + 2 - markerAddress > MaximumChainSpan)
            {
                throw new InvalidDataException($"Model {header[0]} at {address} with length {length} ends more than {MaximumChainSpan} registers past the marker.");
            }

            var registers = new ushort[length + 2];
            registers[0] = header[0];
            registers[1] = header[1];
            var (nextHeader, isCombinedReadRejected) = await ReadBodyAsync(read, address, registers, canCombine, cancellationToken).ConfigureAwait(false);

            // A device that rejects a read across a model boundary does so for every model, so it is asked only once.
            canCombine &= !isCombinedReadRejected;

            models.Add(new SunSpecChainEntry(header[0], address, length, registers));
            address = end;
            header = nextHeader ?? await ReadHeaderAsync(read, address, cancellationToken).ConfigureAwait(false);
        }
    }

    // Fills the registers behind the ID and length registers in chunks. Returns the header after the model when the last
    // chunk had room to carry it and the device answered that read, otherwise null, and whether the device rejected it.
    private static async Task<(ushort[]? NextHeader, bool IsCombinedReadRejected)> ReadBodyAsync(
        SunSpecRegisterReader read, int address, ushort[] registers, bool canCombine, CancellationToken cancellationToken)
    {
        for (var offset = 2; offset < registers.Length; offset += MaximumRegistersPerRead)
        {
            var count = Math.Min(MaximumRegistersPerRead, registers.Length - offset);
            var isLast = offset + count == registers.Length;
            if (canCombine && isLast && count + 2 <= MaximumRegistersPerRead)
            {
                var combined = await read(address + offset, count + 2, cancellationToken).ConfigureAwait(false);
                if (combined is not null)
                {
                    EnsureCount(combined, address + offset, count + 2);
                    combined.AsSpan(0, count).CopyTo(registers.AsSpan(offset));
                    return (combined[count..], false);
                }

                // A device that rejects a read past the body, such as one with only the end register, gets the body
                // and the header separately.
                var rejectedBody = await ReadRequiredAsync(read, address + offset, count, cancellationToken).ConfigureAwait(false);
                rejectedBody.CopyTo(registers, offset);
                return (null, true);
            }

            var body = await ReadRequiredAsync(read, address + offset, count, cancellationToken).ConfigureAwait(false);
            body.CopyTo(registers, offset);
        }

        return (null, false);
    }

    // Returns the ID and length registers, or null for an end model without a length register.
    private static async Task<ushort[]?> ReadHeaderAsync(SunSpecRegisterReader read, int address, CancellationToken cancellationToken)
    {
        var header = await read(address, 2, cancellationToken).ConfigureAwait(false);
        if (header is not null)
        {
            return EnsureCount(header, address, 2);
        }

        // Some devices implement only the single end register and reject a read that goes past it.
        var modelId = await read(address, 1, cancellationToken).ConfigureAwait(false);
        return modelId is [EndModelId] ? null : throw CreateRejectedException(address, 2);
    }

    private static async Task<ushort[]> ReadRequiredAsync(SunSpecRegisterReader read, int address, int count, CancellationToken cancellationToken)
    {
        var registers = await read(address, count, cancellationToken).ConfigureAwait(false)
            ?? throw CreateRejectedException(address, count);

        return EnsureCount(registers, address, count);
    }

    private static InvalidDataException CreateRejectedException(int address, int count)
        => new($"The device rejected reading {count} registers at {address} inside the model chain.");

    private static ushort[] EnsureCount(ushort[] registers, int address, int count)
    {
        if (registers.Length != count)
        {
            throw new InvalidDataException($"The device returned {registers.Length} instead of {count} registers at {address}.");
        }

        return registers;
    }
}
