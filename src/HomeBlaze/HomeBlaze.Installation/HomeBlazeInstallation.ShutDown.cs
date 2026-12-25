using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Registry.Attributes;

namespace HomeBlaze.Installation;

public partial class HomeBlazeInstallation
{
    /// <summary>
    /// Whether Shut down can run: only in a container, where the restart policy starts HomeBlaze again.
    /// </summary>
    [Derived]
    [PropertyAttribute(nameof(ShutDown), KnownAttributes.IsEnabled)]
    public bool ShutDown_IsEnabled => _isRunningInContainer;

    /// <summary>
    /// Stops HomeBlaze gracefully, which exits with code 0.
    /// </summary>
    [Operation(Title = "Shut down", Icon = "PowerSettingsNew", RequiresConfirmation = true,
        Description = "Stops HomeBlaze gracefully. A container with restart: always or unless-stopped starts it again.")]
    public void ShutDown()
    {
        if (!_isRunningInContainer || _stopApplication is null)
        {
            throw new InvalidOperationException("HomeBlaze can only be shut down from the UI in a container, where the restart policy starts it again.");
        }

        _stopApplication();
    }
}
