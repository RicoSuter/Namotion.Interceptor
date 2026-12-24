using HomeBlaze.Abstractions.Devices.Energy;
using HomeBlaze.Energy.Blazor.Editing.Devices;
using HomeBlaze.Energy.Blazor.Texts;
using Namotion.Interceptor;

namespace HomeBlaze.Energy.Blazor.Editing.Devices.Live;

/// <summary>Says what a device or a value does right now, so that an owner recognizes it.</summary>
internal static class LiveText
{
    /// <param name="values">Resolves the address.</param>
    /// <param name="kind">What the address leads to.</param>
    /// <param name="path">The address.</param>
    /// <param name="prefix">What stands in front of a number of now.</param>
    /// <returns>Null for something that is not found or reports nothing.</returns>
    public static string? Get(DeviceValues values, DeviceValueKind kind, string? path, string? prefix = null)
    {
        if (kind == DeviceValueKind.Charger)
        {
            return values.FindSubject(path) is { } subject ? DescribeCharger(subject) : null;
        }

        if (kind == DeviceValueKind.Car)
        {
            return values.FindSubject(path) is null ? null : CarLevelText.DescribeReading(values.ReadCar(path), values.Now);
        }

        return values.Read(path) switch
        {
            { IsConnected: false } => "Not connected",
            { Value: { } value } => prefix + (kind == DeviceValueKind.BatteryLevel ? EnergyFormat.Percent(value) : EnergyFormat.Power(value)),
            _ => null
        };
    }

    private static string? DescribeCharger(IInterceptorSubject subject) => subject switch
    {
        _ when !DeviceActivity.IsConnected(subject) => "Not connected",
        IVehicleChargerState { ChargingPower: > 0m and var power } => $"Now charging with {EnergyFormat.Power(power)}",
        IVehicleChargerState { IsPluggedIn: true } => "A car is plugged in, but does not charge now",
        IVehicleChargerState { IsPluggedIn: false } => "No car is plugged in now",
        _ => null
    };
}
