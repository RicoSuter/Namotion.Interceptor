using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Common;
using HomeBlaze.Abstractions.Devices;
using HomeBlaze.Abstractions.Devices.Energy;
using HomeBlaze.Abstractions.Networking;
using HomeBlaze.Abstractions.Sensors;
using Microsoft.Extensions.Logging;
using Namotion.Devices.Nut.Mapping;
using Namotion.Devices.Nut.Protocol;
using Namotion.Interceptor.Attributes;

namespace Namotion.Devices.Nut;

/// <summary>
/// A UPS of a NUT server. Its live readings are null while the UPS is stale or reports no <c>ups.status</c>. Text
/// values from the server are cut to 256 characters.
/// </summary>
[InterceptorSubject]
public partial class NutUps : IUninterruptiblePowerSupply, IPowerSensor, ITemperatureSensor, IDeviceInfo, ISoftwareState, ITitleProvider, IIconProvider, IConnectionState, ILastUpdatedProvider
{
    private const string NoDescription = "Description unavailable";

    // Bounds for the watts fallback, so that absurd values from a broken or forged server cannot overflow the decimal multiplication.
    private const decimal MaxFallbackLoad = 10m;
    private const decimal MaxFallbackNominalPower = 10_000_000m;

    public NutUps(string name)
    {
        Name = name;
        Description = null;
        ClearLiveReadings();
        Manufacturer = null;
        Model = null;
        SerialNumber = null;
        SoftwareVersion = null;
        IsConnected = false;
        LastUpdated = null;
    }

    /// <summary>The name of the UPS on the server.</summary>
    public partial string Name { get; internal set; }

    /// <summary>The description the server lists for the UPS, or null when none is configured.</summary>
    public partial string? Description { get; internal set; }

    /// <inheritdoc />
    public partial decimal? BatteryLevel { get; internal set; }

    /// <inheritdoc />
    [State(IsDiscrete = true)]
    public partial bool? IsBatteryLow { get; internal set; }

    /// <inheritdoc />
    public partial bool? IsRunningOnBattery { get; internal set; }

    /// <inheritdoc />
    public partial TimeSpan? RemainingBatteryRuntime { get; internal set; }

    /// <inheritdoc />
    public partial bool? IsBatteryReplacementNeeded { get; internal set; }

    /// <summary>
    /// The real power of the load in watts: <c>ups.realpower</c>, or <c>ups.load</c> times <c>ups.realpower.nominal</c>
    /// when the UPS reports no real power.
    /// </summary>
    [State(IsEstimated = true)]
    public partial decimal? Power { get; internal set; }

    /// <inheritdoc />
    public decimal? TotalConsumedEnergy => null;

    /// <summary>The load as a fraction of the nominal power (0..1).</summary>
    [State(Unit = StateUnit.Percent, Position = 348)]
    public partial decimal? Load { get; internal set; }

    /// <summary>The apparent power of the load in volt-amperes (<c>ups.power</c>).</summary>
    [State(Unit = StateUnit.VoltAmpere, Position = 349)]
    public partial decimal? ApparentPower { get; internal set; }

    /// <summary>The rated real power in watts (<c>ups.realpower.nominal</c>).</summary>
    [State(Unit = StateUnit.Watt, Position = 350)]
    public partial decimal? NominalPower { get; internal set; }

    /// <summary>The rated apparent power in volt-amperes (<c>ups.power.nominal</c>).</summary>
    [State(Unit = StateUnit.VoltAmpere, Position = 351)]
    public partial decimal? NominalApparentPower { get; internal set; }

    /// <summary>The input voltage in volts (<c>input.voltage</c>).</summary>
    [State(Unit = StateUnit.Volt, Position = 352)]
    public partial decimal? InputVoltage { get; internal set; }

    /// <summary>The output voltage in volts (<c>output.voltage</c>).</summary>
    [State(Unit = StateUnit.Volt, Position = 353)]
    public partial decimal? OutputVoltage { get; internal set; }

    /// <summary>The battery voltage in volts (<c>battery.voltage</c>).</summary>
    [State(Unit = StateUnit.Volt, Position = 354)]
    public partial decimal? BatteryVoltage { get; internal set; }

    /// <summary>Whether the UPS reports the mains as present (<c>OL</c>).</summary>
    [State(IsDiscrete = true, Position = 355)]
    public partial bool? IsOnline { get; internal set; }

    /// <summary>Whether the UPS reports an overload (<c>OVER</c>).</summary>
    [State(IsDiscrete = true, Position = 356)]
    public partial bool? IsOverloaded { get; internal set; }

    /// <summary>The raw <c>ups.status</c> text, for tokens that have no property.</summary>
    [State(Position = 357)]
    public partial string? StatusFlags { get; internal set; }

    /// <summary>The alarm text of the UPS (<c>ups.alarm</c>).</summary>
    [State(Position = 358)]
    public partial string? Alarm { get; internal set; }

    /// <summary>The input frequency in hertz (<c>input.frequency</c>).</summary>
    [State(Unit = StateUnit.Hertz, Position = 359)]
    public partial decimal? InputFrequency { get; internal set; }

    /// <summary>The output frequency in hertz (<c>output.frequency</c>).</summary>
    [State(Unit = StateUnit.Hertz, Position = 360)]
    public partial decimal? OutputFrequency { get; internal set; }

    /// <summary>The result text of the last self-test (<c>ups.test.result</c>).</summary>
    [State(Position = 361)]
    public partial string? SelfTestResult { get; internal set; }

    /// <summary>The UPS temperature in degrees Celsius (<c>ups.temperature</c>).</summary>
    public partial decimal? Temperature { get; internal set; }

    /// <inheritdoc />
    public partial string? Manufacturer { get; internal set; }

    /// <inheritdoc />
    public partial string? Model { get; internal set; }

    /// <inheritdoc />
    public string? ProductCode => null;

    /// <inheritdoc />
    public partial string? SerialNumber { get; internal set; }

    /// <inheritdoc />
    public string? HardwareRevision => null;

    /// <inheritdoc />
    public partial string? SoftwareVersion { get; internal set; }

    /// <inheritdoc />
    public string? AvailableSoftwareUpdate => null;

    /// <summary>Whether the readings are current, false while the UPS is stale on the server or the server is unreachable.</summary>
    public partial bool IsConnected { get; internal set; }

    /// <inheritdoc />
    [State(Position = 950)]
    public partial DateTimeOffset? LastUpdated { get; internal set; }

    /// <inheritdoc />
    [Derived]
    public string? Title => string.IsNullOrWhiteSpace(Description) ? Name : Description;

    /// <inheritdoc />
    [Derived]
    public string IconName => IsRunningOnBattery == true ? "BatteryAlert" : "BatteryChargingFull";

    /// <inheritdoc />
    [Derived]
    public string? IconColor => (IsBatteryLow, IsRunningOnBattery, IsConnected) switch
    {
        (true, _, _) => "Error",
        (_, true, _) => "Warning",
        (_, _, true) => "Success",
        _ => null
    };

    internal void Update(string description, IReadOnlyDictionary<string, string> variables, DateTimeOffset now, ILogger logger)
    {
        // upsd lists this placeholder when the UPS has no description configured.
        Description = description == NoDescription ? null : NutLineParser.Truncate(description);
        Manufacturer = GetText(variables, "device.mfr");
        Model = GetText(variables, "device.model");
        SerialNumber = GetText(variables, "device.serial");
        SoftwareVersion = GetText(variables, "ups.firmware");

        if (variables.TryGetValue("ups.status", out var status))
        {
            BatteryLevel = GetFraction(variables, "battery.charge", logger);
            IsBatteryLow = NutVariableMapper.HasStatusToken(status, "LB");
            IsRunningOnBattery = NutVariableMapper.HasStatusToken(status, "OB");
            IsBatteryReplacementNeeded = NutVariableMapper.HasStatusToken(status, "RB");
            RemainingBatteryRuntime = GetRuntime(variables, logger);
            Load = GetFraction(variables, "ups.load", logger);
            ApparentPower = GetDecimal(variables, "ups.power", logger);
            NominalPower = GetDecimal(variables, "ups.realpower.nominal", logger);
            // Many consumer UPS report no real power, only the load as a percentage of the nominal power.
            Power = GetDecimal(variables, "ups.realpower", logger) ?? GetPowerFromLoad(Load, NominalPower);
            NominalApparentPower = GetDecimal(variables, "ups.power.nominal", logger);
            InputVoltage = GetDecimal(variables, "input.voltage", logger);
            OutputVoltage = GetDecimal(variables, "output.voltage", logger);
            BatteryVoltage = GetDecimal(variables, "battery.voltage", logger);
            IsOnline = NutVariableMapper.HasStatusToken(status, "OL");
            IsOverloaded = NutVariableMapper.HasStatusToken(status, "OVER");
            StatusFlags = NutLineParser.Truncate(status);
            Alarm = GetText(variables, "ups.alarm");
            InputFrequency = GetDecimal(variables, "input.frequency", logger);
            OutputFrequency = GetDecimal(variables, "output.frequency", logger);
            SelfTestResult = GetText(variables, "ups.test.result");
            Temperature = GetDecimal(variables, "ups.temperature", logger);
        }
        else
        {
            ClearLiveReadings();
        }

        IsConnected = true;
        LastUpdated = now;
    }

    internal void MarkStale()
    {
        ClearLiveReadings();
        IsConnected = false;
    }

    private void ClearLiveReadings()
    {
        BatteryLevel = null;
        IsBatteryLow = null;
        IsRunningOnBattery = null;
        RemainingBatteryRuntime = null;
        IsBatteryReplacementNeeded = null;
        Power = null;
        Load = null;
        ApparentPower = null;
        NominalPower = null;
        NominalApparentPower = null;
        InputVoltage = null;
        OutputVoltage = null;
        BatteryVoltage = null;
        IsOnline = null;
        IsOverloaded = null;
        StatusFlags = null;
        Alarm = null;
        InputFrequency = null;
        OutputFrequency = null;
        SelfTestResult = null;
        Temperature = null;
    }

    private static string? GetText(IReadOnlyDictionary<string, string> variables, string key)
    {
        return variables.TryGetValue(key, out var value) ? NutLineParser.Truncate(value) : null;
    }

    private decimal? GetDecimal(IReadOnlyDictionary<string, string> variables, string key, ILogger logger)
    {
        if (!variables.TryGetValue(key, out var text))
        {
            return null;
        }

        var value = NutVariableMapper.ParseDecimal(text);
        if (value is null)
        {
            LogUnparseableValue(logger, Name, key, NutLineParser.Truncate(text));
        }

        return value;
    }

    private static decimal? GetPowerFromLoad(decimal? load, decimal? nominalPower) =>
        load is >= 0 and <= MaxFallbackLoad && nominalPower is >= 0 and <= MaxFallbackNominalPower
            ? load * nominalPower
            : null;

    private decimal? GetFraction(IReadOnlyDictionary<string, string> variables, string key, ILogger logger)
    {
        return GetDecimal(variables, key, logger) / 100m;
    }

    private TimeSpan? GetRuntime(IReadOnlyDictionary<string, string> variables, ILogger logger)
    {
        var seconds = GetDecimal(variables, "battery.runtime", logger);
        return seconds is >= 0 && (double)seconds.Value <= TimeSpan.MaxValue.TotalSeconds
            ? TimeSpan.FromSeconds((double)seconds.Value)
            : null;
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "NUT UPS {Name} variable {Variable} has the unparseable value '{Value}'")]
    private static partial void LogUnparseableValue(ILogger logger, string name, string variable, string value);
}
