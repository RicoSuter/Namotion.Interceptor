using Namotion.Interceptor;
using Namotion.Interceptor.Interceptors;

namespace Namotion.Devices.Wallbox.Tests.Testing;

/// <summary>
/// Configures another serial number right before the charger reads it for the given time since the last status, as a user who changes it at that moment.
/// </summary>
internal sealed class SerialNumberSwitch : IReadInterceptor
{
    private readonly WallboxCharger _charger;
    private readonly string _serialNumber;
    private readonly int _read;
    private int _reads;
    private bool _isSwitched;

    private SerialNumberSwitch(WallboxCharger charger, string serialNumber, int read)
    {
        _charger = charger;
        _serialNumber = serialNumber;
        _read = read;
    }

    /// <param name="charger">The charger.</param>
    /// <param name="serialNumber">The serial number that is configured.</param>
    /// <param name="read">The read of the serial number after the first status, counted from 1.</param>
    public static SerialNumberSwitch Attach(WallboxCharger charger, string serialNumber, int read)
    {
        var serialNumberSwitch = new SerialNumberSwitch(charger, serialNumber, read);
        var context = InterceptorSubjectContext.Create().WithService(() => serialNumberSwitch, _ => false);
        ((IInterceptorSubject)charger).Context.AddFallbackContext(context);
        return serialNumberSwitch;
    }

    /// <summary>Whether the serial number was changed.</summary>
    public bool IsSwitched => _isSwitched;

    public TProperty ReadProperty<TProperty>(ref PropertyReadContext<TProperty> context, ReadInterceptionDelegate<TProperty> next)
    {
        if (context.Property.Name == nameof(WallboxCharger.SerialNumber) && !_isSwitched && _charger.LastUpdated is not null && ++_reads == _read)
        {
            _isSwitched = true;
            _charger.SerialNumber = _serialNumber;
        }

        return next(ref context);
    }
}
