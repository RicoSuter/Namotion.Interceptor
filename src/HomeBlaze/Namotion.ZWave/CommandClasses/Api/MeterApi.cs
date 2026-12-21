using Namotion.ZWave.Network;

namespace Namotion.ZWave.CommandClasses;

/// <summary>Meter of an endpoint.</summary>
public sealed class MeterApi : ZWaveCommandClassApi
{
    private const int ExtendedScale = 7;
    private const int VersionTwoMaximumScale = 3;

    // Rate type 0 is "unspecified"; from version 4 it shares a byte with the scale, so it is always written with one.
    private const MeterGetRateType UnspecifiedRateType = 0;

    internal MeterApi(ZWaveEndpoint endpoint)
        : base(endpoint, ZWaveCommandClassId.Meter)
    {
    }

    /// <summary>Gets the meter type, supported scales and reset support the interview read (version 2), or null.</summary>
    public MeterSupportedReport? Supported => Endpoint.GetCapabilityReport<MeterSupportedReport>();

    /// <summary>
    /// Reads the value, in <paramref name="scale"/> when given (see <see cref="MeterReport.Scale"/>); then only a report in
    /// that scale answers. The scale is sent from version 2: 0 to 3 in version 2, 0 to 7 in version 3, and from version 4
    /// 7 and above as 7 with Scale 2 carrying the rest. Version 1 sends no scale.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The endpoint's version cannot express <paramref name="scale"/>; thrown before anything is queued.</exception>
    /// <inheritdoc cref="ZWaveEndpoint.GetAsync{TReport}" path="/exception"/>
    public Task<MeterReport> GetAsync(int? scale = null, CancellationToken cancellationToken = default) =>
        Endpoint.GetAsync<MeterReport>(CreateGet(scale), report => scale is null || report.Scale == scale, cancellationToken);

    /// <summary>Reads the meter type, supported scales and reset support (version 2).</summary>
    /// <inheritdoc cref="ZWaveEndpoint.GetAsync{TReport}" path="/exception"/>
    public Task<MeterSupportedReport> GetSupportedAsync(CancellationToken cancellationToken = default) =>
        Endpoint.GetAsync<MeterSupportedReport>(new MeterSupportedGet(), cancellationToken: cancellationToken);

    /// <summary>Resets all accumulated values of the meter (version 2).</summary>
    /// <inheritdoc cref="ZWaveEndpoint.SendAsync" path="/exception"/>
    public Task ResetAsync(CancellationToken cancellationToken = default) =>
        Endpoint.SendAsync(new MeterReset(), cancellationToken);

    /// <summary>
    /// The highest scale a Meter Get of <paramref name="version"/> can carry: 3 in version 2, 7 in version 3, and from
    /// version 4 7 plus Scale 2. Version 1 sends no scale, so any scale up to 7 is accepted and only filters the report.
    /// </summary>
    internal static int GetMaximumScale(byte version) => version switch
    {
        >= 4 => ExtendedScale + byte.MaxValue,
        2 => VersionTwoMaximumScale,
        _ => ExtendedScale
    };

    // The same Get is valid in every version: the encoder writes only the fields of the endpoint's version. Scale 2 is not
    // written before version 4, so a scale above 7 is rejected here.
    internal MeterGet CreateGet(int? scale)
    {
        if (scale is not { } value)
        {
            return new MeterGet();
        }

        var maximum = GetMaximumScale(CommandEncoding.GetEncodingVersion(Endpoint, CommandClass));
        if (value < 0 || value > maximum)
        {
            throw new ArgumentOutOfRangeException(nameof(scale), value, $"The scale must be 0 to {maximum} in the endpoint's Meter version.");
        }

        return new MeterGet
        {
            Scale = (byte)Math.Min(value, ExtendedScale),
            RateType = UnspecifiedRateType,
            Scale2 = value >= ExtendedScale ? (byte)(value - ExtendedScale) : null
        };
    }
}
