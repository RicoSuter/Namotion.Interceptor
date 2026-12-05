namespace Namotion.ZWave.CommandClasses;

/// <summary>
/// The answer to a Supervision session of a received frame.
/// </summary>
/// <param name="Endpoint">The endpoint in effect where the Supervision Get was unwrapped, to which the report is sent.</param>
/// <param name="LayersOutsideSupervision">The encapsulations that were outside the Supervision Get, in which the report is sent back.</param>
/// <param name="Report">The Supervision Report to send.</param>
public sealed record ZWaveSupervisionAnswer(byte Endpoint, ZWaveEncapsulationLayers LayersOutsideSupervision, SupervisionReport Report);
