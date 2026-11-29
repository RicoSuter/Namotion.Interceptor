namespace Namotion.ZWave.CommandClasses;

/// <summary>
/// The base of the typed command class APIs of an endpoint: thin wrappers of <see cref="ZWaveEndpoint.SendAsync"/> and
/// <see cref="ZWaveEndpoint.GetAsync{TReport}"/> that do not check whether the endpoint supports the command class, so a
/// command can probe an endpoint. A command is encoded in the version the endpoint reported for the command class, 1 while
/// it is not known; a command that version lacks throws <see cref="ArgumentOutOfRangeException"/> before anything is sent.
/// </summary>
public abstract class ZWaveCommandClassApi
{
    private protected ZWaveCommandClassApi(ZWaveEndpoint endpoint, ZWaveCommandClassId commandClass)
    {
        Endpoint = endpoint;
        CommandClass = commandClass;
    }

    public ZWaveEndpoint Endpoint { get; }

    public ZWaveCommandClassId CommandClass { get; }

    /// <summary>Gets whether the endpoint supports the command class.</summary>
    public bool IsSupported => Endpoint.Supports(CommandClass);

    /// <summary>Gets the version the endpoint reported for the command class, 0 while it is not known or not supported.</summary>
    public byte Version => Endpoint.SupportedCommandClasses.GetValueOrDefault(CommandClass);

    /// <summary>Throws unless <paramref name="value"/> is a level of Basic or Multilevel Switch: 0 to 99, or 0xFF.</summary>
    private protected static void ThrowIfNotLevel(byte value, string parameterName)
    {
        if (value > 99 && value != 0xFF)
        {
            throw new ArgumentOutOfRangeException(parameterName, value, "The level must be 0 to 99, or 0xFF for on at the last level.");
        }
    }
}
