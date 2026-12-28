namespace Namotion.ZWave.CommandClasses;

/// <summary>
/// The Supervision Get a received command came through, which the receiver answers with a Supervision Report.
/// </summary>
/// <param name="SessionId">The session ID of the Supervision Get.</param>
/// <param name="Endpoint">The endpoint in effect where the Supervision Get was unwrapped, to which the report is sent: 0 unless a Multi Channel or Multi Instance encapsulation was outside the Supervision Get.</param>
/// <param name="LayersOutsideSupervision">The encapsulations that were outside the Supervision Get.</param>
public readonly record struct ZWaveSupervisionSession(byte SessionId, byte Endpoint, ZWaveEncapsulationLayers LayersOutsideSupervision);
