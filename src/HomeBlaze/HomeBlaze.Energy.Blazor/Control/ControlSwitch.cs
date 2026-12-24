using HomeBlaze.Energy.Configuration;
using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Loads.Setpoints;
using HomeBlaze.Storage.Abstractions;
using MudBlazor;
using Namotion.Interceptor.Tracking.Parent;

namespace HomeBlaze.Energy.Blazor.Control;

/// <summary>
/// Changes what an energy manager controls, and saves it. The settings do not contain any of it, so that saving them never switches something on again.
/// </summary>
internal static class ControlSwitch
{
    /// <summary>Lets an energy manager control its wallboxes.</summary>
    public static Task StartAsync(EnergyManager manager, ISnackbar snackbar)
    {
        (manager.Mode, manager.IsEnabled) = (EnergyManagerMode.Active, true);
        return SaveAsync(manager, snackbar, "after a restart of HomeBlaze the energy manager controls nothing");
    }

    /// <summary>
    /// Lets an energy manager only simulate again, which gives the wallboxes back. Its <see cref="EnergyManager.Mode"/> stays active, because it has controlled
    /// them: a wallbox that never charges stays off, and the owner is warned about a cable that nothing protects anymore.
    /// </summary>
    public static Task StopAsync(EnergyManager manager, ISnackbar snackbar)
    {
        manager.IsEnabled = false;
        return SaveAsync(manager, snackbar, "after a restart of HomeBlaze the energy manager controls your wallboxes again");
    }

    /// <summary>Changes how a wallbox charges.</summary>
    public static async Task SetModeAsync(EnergyManager manager, FlexibleLoadAdapter load, FlexibleLoadMode mode, ISnackbar snackbar)
    {
        load.Mode = mode;

        // At once, because the control would otherwise miss a mode that is chosen only for a moment, which lets it go on after a pause of somebody else.
        await manager.ApplyConfigurationAsync(CancellationToken.None);
        await SaveAsync(manager, snackbar, "it only holds until HomeBlaze is restarted");
    }

    private static async Task SaveAsync(EnergyManager manager, ISnackbar snackbar, string consequence)
    {
        var isSaved = false;
        try
        {
            isSaved = manager.TryGetFirstParent<IConfigurationWriter>() is { } writer && await writer.WriteConfigurationAsync(manager, CancellationToken.None);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            // Told below.
        }

        if (!isSaved)
        {
            snackbar.Add($"This could not be saved, so {consequence}.", Severity.Warning);
        }
    }
}
