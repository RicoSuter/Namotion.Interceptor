namespace Namotion.ZWave.Network;

/// <summary>
/// A parameterless Get whose report implements <see cref="CommandClasses.IZWaveValueReport"/>, with the command class
/// version that introduced it; <see cref="ReadAsync"/> sends it and waits for the report or the report timeout.
/// </summary>
internal readonly record struct ValueReportGet(byte MinimumVersion, Func<ZWaveEndpoint, CancellationToken, Task> ReadAsync);
