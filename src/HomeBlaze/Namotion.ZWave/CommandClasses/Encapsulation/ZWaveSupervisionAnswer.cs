namespace Namotion.ZWave.CommandClasses;

/// <summary>
/// The answer to a Supervision session of a received frame.
/// </summary>
/// <param name="Endpoint">The endpoint the supervised commands came from, to which the report is sent.</param>
/// <param name="Report">The Supervision Report to send.</param>
public sealed record ZWaveSupervisionAnswer(byte Endpoint, SupervisionReport Report);
