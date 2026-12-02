using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Sensors;
using Namotion.Devices.ZWave.Mapping;
using Namotion.Interceptor.Attributes;
using Namotion.ZWave.CommandClasses;

namespace Namotion.Devices.ZWave;

/// <summary>The air temperature of an endpoint (Multilevel Sensor type 1), in °C also when the device reports °F.</summary>
[InterceptorSubject]
public partial class ZWaveTemperatureSensor : ZWaveComponent, ITemperatureSensor, ITitleProvider, IIconProvider
{
    internal ZWaveTemperatureSensor(ZWaveDevice device, ZWaveComponentKey key, ZWaveCommandClassId source)
        : base(device, key, source)
    {
        Temperature = null;
    }

    /// <inheritdoc />
    [State]
    public partial decimal? Temperature { get; internal set; }

    /// <inheritdoc />
    [Derived]
    public string? Title => FormatTitle("Temperature", Endpoint);

    /// <inheritdoc />
    [Derived]
    public string IconName => "Thermostat";

    internal void Apply(decimal temperature, DateTimeOffset timestamp)
    {
        Temperature = temperature;
        LastUpdated = timestamp;
    }
}
