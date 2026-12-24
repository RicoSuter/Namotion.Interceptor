using HomeBlaze.Abstractions.Devices.Energy;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;

namespace HomeBlaze.Energy.Loads;

/// <summary>
/// Where the measured power of a load is.
/// </summary>
/// <param name="Path">The configured path of the device.</param>
/// <param name="Property">The property with the power in W, or null without one.</param>
/// <param name="Problem">Why there is no property, as the end of a sentence that begins with the path. Null with one.</param>
/// <param name="ReportingDelay">The longest time after which a change of the power is visible.</param>
/// <param name="IsWaitingForPower">
/// Whether the installation has no power left for the load. That it draws nothing then does not mean that it wants nothing.
/// </param>
internal sealed record LoadPowerSource(
    string Path, RegisteredSubjectProperty? Property, string? Problem, TimeSpan ReportingDelay, bool IsWaitingForPower)
{
    /// <summary>
    /// Creates the source for the power of a vehicle charger.
    /// </summary>
    /// <param name="path">The configured path.</param>
    /// <param name="subject">The subject that the path leads to, or null without one.</param>
    /// <param name="reportingDelay">The <see cref="ReportingDelay"/>.</param>
    public static LoadPowerSource Create(string? path, IInterceptorSubject? subject, TimeSpan reportingDelay)
    {
        var charger = subject as IVehicleChargerState;
        var property = charger is null ? null : subject?.TryGetRegisteredProperty(nameof(charger.ChargingPower));
        var problem = subject is null || charger is not null ? "was not found" : "leads to no vehicle charger";
        var isWaitingForPower = charger is { IsWaitingForPower: true };
        return new LoadPowerSource(path ?? string.Empty, property, property is null ? problem : null, reportingDelay, isWaitingForPower);
    }
}
