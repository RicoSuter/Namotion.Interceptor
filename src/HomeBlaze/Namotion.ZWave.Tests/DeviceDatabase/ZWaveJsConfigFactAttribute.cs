namespace Namotion.ZWave.Tests.DeviceDatabase;

/// <summary>
/// A fact that runs only when <see cref="ConfigVariable"/> names the packages/config/config directory of a zwave-js checkout.
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
public sealed class ZWaveJsConfigFactAttribute : FactAttribute
{
    public const string ConfigVariable = "ZWAVE_JS_CONFIG";

    public ZWaveJsConfigFactAttribute()
    {
        if (ConfigDirectory is null)
        {
            Skip = $"Reads the zwave-js device files; set {ConfigVariable} to the packages/config/config directory of a zwave-js checkout to run it.";
        }
    }

    /// <summary>The config directory, or null when <see cref="ConfigVariable"/> is not set or does not name a directory with device files.</summary>
    public static string? ConfigDirectory
        => Environment.GetEnvironmentVariable(ConfigVariable) is { Length: > 0 } directory && Directory.Exists(Path.Combine(directory, "devices"))
            ? directory
            : null;
}
