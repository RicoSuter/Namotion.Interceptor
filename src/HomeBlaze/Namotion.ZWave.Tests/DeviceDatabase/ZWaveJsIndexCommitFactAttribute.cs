namespace Namotion.ZWave.Tests.DeviceDatabase;

/// <summary>
/// A fact that runs only when <see cref="ZWaveJsConfigFactAttribute.ConfigVariable"/> names the config directory of a
/// zwave-js clone that is checked out at the commit the embedded device index was built from.
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
public sealed class ZWaveJsIndexCommitFactAttribute : FactAttribute
{
    public ZWaveJsIndexCommitFactAttribute()
    {
        if (ZWaveJsConfigFactAttribute.ConfigDirectory is not { } configDirectory)
        {
            Skip = $"Builds the device index from the zwave-js device files; set {ZWaveJsConfigFactAttribute.ConfigVariable} to the packages/config/config directory of a zwave-js checkout to run it.";
            return;
        }

        var indexCommit = EmbeddedDeviceIndex.Commit;
        var cloneCommit = GitHead.TryReadCommit(configDirectory);
        if (indexCommit is null || cloneCommit != indexCommit)
        {
            Skip = $"The embedded device index was built from zwave-js {indexCommit ?? "(unknown commit)"}, but the clone at {configDirectory} is at {cloneCommit ?? "an unknown commit"}; check out that commit to compare.";
        }
    }
}
