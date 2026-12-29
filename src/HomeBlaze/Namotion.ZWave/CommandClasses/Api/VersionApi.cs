namespace Namotion.ZWave.CommandClasses;

/// <summary>Version of an endpoint.</summary>
public sealed class VersionApi : ZWaveCommandClassApi
{
    internal VersionApi(ZWaveEndpoint endpoint)
        : base(endpoint, ZWaveCommandClassId.Version)
    {
    }

    /// <summary>Reads the library type, the protocol and the firmware versions.</summary>
    /// <inheritdoc cref="ZWaveEndpoint.GetAsync{TReport}" path="/exception"/>
    public Task<VersionReport> GetAsync(CancellationToken cancellationToken = default) =>
        Endpoint.GetAsync<VersionReport>(new VersionGet(), cancellationToken: cancellationToken);

    /// <summary>Reads the version the endpoint implements of a command class; 0 means it does not support it.</summary>
    /// <inheritdoc cref="ZWaveEndpoint.GetAsync{TReport}" path="/exception"/>
    public async Task<byte> GetCommandClassVersionAsync(ZWaveCommandClassId commandClass, CancellationToken cancellationToken = default)
    {
        var report = await Endpoint.GetAsync<VersionCommandClassReport>(
            new VersionCommandClassGet { RequestedCommandClass = commandClass },
            report => report.RequestedCommandClass == commandClass,
            cancellationToken).ConfigureAwait(false);
        return report.CommandClassVersion;
    }
}
