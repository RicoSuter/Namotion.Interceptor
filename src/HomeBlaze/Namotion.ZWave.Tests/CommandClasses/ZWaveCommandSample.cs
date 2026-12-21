namespace Namotion.ZWave.Tests.CommandClasses;

/// <summary>
/// A generated sample payload of one command, with every parameter of its latest version present. A command byte matches
/// the command when <c>(commandByte &amp; CommandMask) == Command</c>; the other bits carry data.
/// </summary>
internal sealed record ZWaveCommandSample(string TypeName, byte CommandClass, byte Command, byte MinimumVersion, byte LatestVersion, byte[] Payload, byte CommandMask = 0xFF)
{
    public bool Matches(byte commandClass, byte command) => commandClass == CommandClass && (command & CommandMask) == Command;
}
