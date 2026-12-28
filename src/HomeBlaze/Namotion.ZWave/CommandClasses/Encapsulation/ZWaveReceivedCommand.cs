namespace Namotion.ZWave.CommandClasses;

/// <summary>
/// A command carried by a received frame.
/// </summary>
/// <param name="Command">The command, or an <see cref="UnknownCommand"/> when it was not decoded.</param>
/// <param name="Endpoint">The endpoint that sent it: 0 for the root device, the source endpoint of a Multi Channel encapsulation or the instance of a Multi Instance encapsulation otherwise.</param>
/// <param name="Encapsulation">The encapsulations it came through.</param>
/// <param name="Supervision">The Supervision Get it came through, to answer with a Supervision Report, or null.</param>
public sealed record ZWaveReceivedCommand(IZWaveCommand Command, byte Endpoint, ZWaveEncapsulationLayers Encapsulation, ZWaveSupervisionSession? Supervision);
