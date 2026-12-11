namespace Namotion.Devices.SunSpec.Discovery;

/// <summary>
/// Reads <paramref name="count"/> holding registers at <paramref name="address"/>, or returns <c>null</c> when the
/// device permanently rejects the request (Modbus exception codes 1 to 3).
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
/// Finds the "SunS" marker and walks the model chain behind it.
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

    // The base addresses the SunSpec specification allows for the marker, in the order they are tried.
    private static readonly int[] MarkerAddresses = [40000, 50000, 0];

    /// <summary>
    /// Reads the chain, or returns <c>null</c> when no allowed base address holds the "SunS" marker. With
    /// <paramref name="knownMarkerAddress"/> only that address is tried, so a device that answers the marker read wrongly
    /// for a moment, while it restarts, never gets reads at base addresses it may not support.
    /// </summary>
    /// <exception cref="InvalidDataException">
    /// The chain is malformed: it overruns the address space, has more than <see cref="MaximumModelCount"/> models, has a
    /// model with ID 0, or a
    /// read inside it is rejected or returns the wrong number of registers. A rejected read of a model's ID and length
    /// registers is accepted when the ID register alone holds the end model ID.
    /// </exception>
    public static async Task<SunSpecChain?> ReadAsync(SunSpecRegisterReader read, int? knownMarkerAddress, CancellationToken cancellationToken)
    {
        foreach (var markerAddress in knownMarkerAddress is { } known ? [known] : MarkerAddresses)
        {
            var marker = await read(markerAddress, 2, cancellationToken).ConfigureAwait(false);
            if (marker is [0x5375, 0x6E53])
            {
                var models = await ReadModelsAsync(read, markerAddress + 2, cancellationToken).ConfigureAwait(false);
                return new SunSpecChain(markerAddress, models);
            }
        }

        return null;
    }

    // Every model advances the address by at least its two header registers and must end inside the address space,
    // so the walk terminates and the total allocation is bounded by the address space.
    private static async Task<IReadOnlyList<SunSpecChainEntry>> ReadModelsAsync(SunSpecRegisterReader read, int address, CancellationToken cancellationToken)
    {
        var models = new List<SunSpecChainEntry>();
        while (true)
        {
            if (address + 2 > AddressCount)
            {
                throw new InvalidDataException($"The model chain runs past address 65535 at {address}.");
            }

            var header = await ReadHeaderAsync(read, address, cancellationToken).ConfigureAwait(false);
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
            if (end > AddressCount)
            {
                throw new InvalidDataException($"Model {header[0]} at {address} with length {length} runs past address 65535.");
            }

            var registers = new ushort[length + 2];
            registers[0] = header[0];
            registers[1] = header[1];
            for (var offset = 2; offset < registers.Length; offset += MaximumRegistersPerRead)
            {
                var count = Math.Min(MaximumRegistersPerRead, registers.Length - offset);
                var block = await ReadRequiredAsync(read, address + offset, count, cancellationToken).ConfigureAwait(false);
                block.CopyTo(registers, offset);
            }

            models.Add(new SunSpecChainEntry(header[0], address, length, registers));
            address = end;
        }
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
