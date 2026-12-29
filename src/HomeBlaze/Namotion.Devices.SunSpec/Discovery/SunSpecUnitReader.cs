using Namotion.Interceptor.Modbus.Client;

namespace Namotion.Devices.SunSpec.Discovery;

/// <summary>
/// Reads the holding registers of one unit for the chain reader.
/// </summary>
internal static class SunSpecUnitReader
{
    /// <summary>
    /// Creates a reader that returns <c>null</c> for registers the device rejects as unsupported and throws
    /// <see cref="InvalidDataException"/> for a reply that does not fit, so only this unit is skipped.
    /// </summary>
    public static SunSpecRegisterReader Create(ModbusDiscoveryContext context, byte unitId)
        => (address, count, cancellationToken) => ReadAsync(context, unitId, address, count, cancellationToken);

    // A permanent rejection means the registers do not exist and a reply that does not fit ends the marker search or
    // makes the chain malformed, which the chain reader handles; a gateway error skips the unit in
    // SunSpecDiscovery.DiscoverUnitAsync; anything else, such as a lost connection, fails the connect attempt.
    private static async Task<ushort[]?> ReadAsync(ModbusDiscoveryContext context, byte unitId, int address, int count, CancellationToken cancellationToken)
    {
        try
        {
            return await context.ReadHoldingRegistersAsync(address, count, unitId, cancellationToken).ConfigureAwait(false);
        }
        catch (ModbusResponseException exception) when (exception.IsPermanentRejection)
        {
            return null;
        }
        catch (ModbusProtocolException exception)
        {
            // The reply was read in full, so the connection stays usable and only this unit is skipped.
            throw new InvalidDataException(exception.Message, exception);
        }
    }
}
