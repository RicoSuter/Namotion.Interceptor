using System.Collections.Frozen;
using Namotion.ZWave.CommandClasses;

namespace Namotion.Devices.ZWave.Mapping;

/// <summary>What a Multilevel Sensor reading sets.</summary>
internal enum ZWaveSensorTarget
{
    Generic,
    Temperature,
    Humidity,
    Illuminance,
    RainRate,
    TotalRain,
    CarbonDioxide
}

/// <summary>What a meter reading sets.</summary>
internal enum ZWaveMeterTarget
{
    Generic,
    Energy,
    Power
}

/// <summary>Maps Multilevel Sensor and Meter readings to the components and units of the HomeBlaze contracts.</summary>
internal static class ZWaveSensorMapping
{
    private const byte FirstScale = 0;
    private const byte SecondScale = 1;
    private const int KilowattHourScale = 0;
    private const int WattScale = 2;

    // The quantities of the meter scales, indexed by scale; null where the meter type defines no such scale.
    private static readonly string?[] ElectricQuantities =
        ["Energy", "ApparentEnergy", "Power", "PulseCount", "Voltage", "Current", "PowerFactor", "ReactivePower", "ReactiveEnergy"];
    private static readonly string?[] GasQuantities = ["Volume", "VolumeCubicFeet", null, "PulseCount"];
    private static readonly string?[] WaterQuantities = ["Volume", "VolumeCubicFeet", "VolumeGallons", "PulseCount"];
    private static readonly string?[] ThermalQuantities = ["Energy", null, null, "PulseCount"];
    private static readonly string?[] UnknownQuantities = [null, null, null, "PulseCount"];

    // Built once, as a meter names the generic entry of its reading on every report.
    private static readonly FrozenDictionary<(MeterType MeterType, int Scale), string> MeterNames = (
        from meterType in new[] { MeterType.ElectricMeter, MeterType.GasMeter, MeterType.WaterMeter, MeterType.HeatingMeter, MeterType.CoolingMeter }
        from scale in Enumerable.Range(0, ElectricQuantities.Length)
        select (meterType, scale)).ToFrozenDictionary(key => key, key => BuildMeterName(key.meterType, key.scale));

    /// <summary>
    /// Classifies a reading: Air temperature in °C or °F, relative humidity in percent, illuminance in lux, rain rate in
    /// mm/h or in/h, the general purpose value of an endpoint with a rain rate (total rain) and CO₂ in ppm map to a
    /// contract; every other type or scale is generic.
    /// </summary>
    public static ZWaveSensorTarget ClassifyMultilevel(SensorMultilevelSensorType sensorType, byte scale, bool hasRainRate) => sensorType switch
    {
        SensorMultilevelSensorType.Temperature when scale <= SecondScale => ZWaveSensorTarget.Temperature,
        SensorMultilevelSensorType.RelativeHumidity when scale == FirstScale => ZWaveSensorTarget.Humidity,
        SensorMultilevelSensorType.Luminance when scale == SecondScale => ZWaveSensorTarget.Illuminance,
        SensorMultilevelSensorType.RainRate when scale <= SecondScale => ZWaveSensorTarget.RainRate,
        SensorMultilevelSensorType.GeneralPurposeValue when hasRainRate => ZWaveSensorTarget.TotalRain,
        SensorMultilevelSensorType.Co2Level when scale == FirstScale => ZWaveSensorTarget.CarbonDioxide,
        _ => ZWaveSensorTarget.Generic
    };

    /// <summary>Converts a reading to the unit of its target: °F to °C, percent to a fraction, in/h to mm/h.</summary>
    public static decimal ConvertMultilevel(ZWaveSensorTarget target, byte scale, decimal value) => target switch
    {
        ZWaveSensorTarget.Temperature when scale == SecondScale => ZWaveValueConversion.FahrenheitToCelsius(value),
        ZWaveSensorTarget.Humidity => ZWaveValueConversion.PercentToFraction(value),
        ZWaveSensorTarget.RainRate when scale == SecondScale => ZWaveValueConversion.InchesToMillimeters(value),
        _ => value
    };

    /// <summary>Gets the component kind of a target.</summary>
    public static ZWaveComponentKind GetKind(ZWaveSensorTarget target) => target switch
    {
        ZWaveSensorTarget.Temperature => ZWaveComponentKind.TemperatureSensor,
        ZWaveSensorTarget.Humidity => ZWaveComponentKind.HumiditySensor,
        ZWaveSensorTarget.Illuminance => ZWaveComponentKind.LightSensor,
        ZWaveSensorTarget.RainRate or ZWaveSensorTarget.TotalRain => ZWaveComponentKind.RainSensor,
        ZWaveSensorTarget.CarbonDioxide => ZWaveComponentKind.CarbonDioxideSensor,
        _ => ZWaveComponentKind.Sensor
    };

    /// <summary>Gets the name of a generic Multilevel Sensor entry: the generated member, or <c>Type{n}</c>.</summary>
    public static string GetMultilevelName(SensorMultilevelSensorType sensorType) =>
        Enum.IsDefined(sensorType) ? sensorType.ToString() : $"Type{(byte)sensorType}";

    /// <summary>Gets the label of a Multilevel Sensor type from the sensor registry, or its name.</summary>
    public static string GetMultilevelLabel(SensorMultilevelSensorType sensorType) =>
        ZWaveSensorTypes.Get((byte)sensorType)?.Label ?? GetMultilevelName(sensorType);

    /// <summary>Classifies a meter reading: electric kWh is energy, electric W is power, every other one is generic.</summary>
    public static ZWaveMeterTarget ClassifyMeter(MeterType meterType, int scale) => meterType != MeterType.ElectricMeter
        ? ZWaveMeterTarget.Generic
        : scale switch
        {
            KilowattHourScale => ZWaveMeterTarget.Energy,
            WattScale => ZWaveMeterTarget.Power,
            _ => ZWaveMeterTarget.Generic
        };

    /// <summary>Gets the name of a generic meter entry: the meter type and the quantity, such as <c>ElectricVoltage</c>.</summary>
    public static string GetMeterName(MeterType meterType, int scale) =>
        MeterNames.TryGetValue((meterType, scale), out var name) ? name : BuildMeterName(meterType, scale);

    /// <summary>Gets the label of a meter scale from the meter registry, such as "Electric V".</summary>
    public static string GetMeterLabel(MeterType meterType, int scale)
    {
        var definition = ZWaveMeterTypes.Get((byte)meterType);
        return definition is null
            ? GetMeterName(meterType, scale)
            : $"{definition.Name} {definition.GetScale(scale)?.Label ?? $"scale {scale}"}";
    }

    private static string BuildMeterName(MeterType meterType, int scale)
    {
        var (type, quantities) = meterType switch
        {
            MeterType.ElectricMeter => ("Electric", ElectricQuantities),
            MeterType.GasMeter => ("Gas", GasQuantities),
            MeterType.WaterMeter => ("Water", WaterQuantities),
            MeterType.HeatingMeter => ("Heating", ThermalQuantities),
            MeterType.CoolingMeter => ("Cooling", ThermalQuantities),
            _ => ($"Meter{(byte)meterType}", UnknownQuantities)
        };

        var quantity = scale >= 0 && scale < quantities.Length ? quantities[scale] : null;
        return type + (quantity ?? $"Scale{scale}");
    }
}
