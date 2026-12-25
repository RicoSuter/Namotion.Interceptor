namespace Namotion.Devices.Matter.Tests;

/// <summary>A fact about a rule that applies only on Windows, skipped elsewhere.</summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
public sealed class WindowsFactAttribute : FactAttribute
{
    public WindowsFactAttribute()
    {
        if (!OperatingSystem.IsWindows())
        {
            Skip = "The rule applies only on Windows.";
        }
    }
}
