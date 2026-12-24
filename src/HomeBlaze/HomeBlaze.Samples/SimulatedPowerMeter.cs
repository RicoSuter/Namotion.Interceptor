using System.ComponentModel;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Sensors;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Registry.Attributes;

namespace HomeBlaze.Samples;

/// <summary>
/// A power meter of a <see cref="SimulatedHouse"/>. Every meter measures above 0 for what flows into the house: from the grid, from the PV, or into
/// the household. It can be taken offline to try out missing values.
/// </summary>
[DisplayName("Simulated power meter")]
[SubjectIcon("ElectricMeter")]
[ExcludeFromCreation]
[InterceptorSubject]
public partial class SimulatedPowerMeter : IPowerMeter, ITitleProvider, IIconProvider
{
    // Guards the reading together with the state writes that depend on it.
    private readonly Lock _lock = new();
    private (decimal Power, decimal ImportedEnergy, decimal? ExportedEnergy)? _reading;

    /// <param name="title">The title of the meter.</param>
    public SimulatedPowerMeter(string title)
    {
        Title = title;
    }

    /// <inheritdoc />
    public string Title { get; }

    /// <inheritdoc />
    public string? IconName => "ElectricMeter";

    /// <inheritdoc />
    [Derived]
    public string? IconColor => IsOffline ? "Error" : null;

    /// <inheritdoc />
    public partial decimal? MeasuredPower { get; internal set; }

    /// <inheritdoc />
    public partial decimal? TotalImportedEnergy { get; internal set; }

    /// <inheritdoc />
    public partial decimal? TotalExportedEnergy { get; internal set; }

    /// <summary>
    /// Whether the meter is offline, so that its values are unknown.
    /// </summary>
    [State("Offline", IsDiscrete = true, Position = 1)]
    public partial bool IsOffline { get; internal set; }

    [Derived]
    [PropertyAttribute(nameof(TakeOffline), KnownAttributes.IsEnabled)]
    public bool TakeOffline_IsEnabled => !IsOffline;

    [Derived]
    [PropertyAttribute(nameof(BringOnline), KnownAttributes.IsEnabled)]
    public bool BringOnline_IsEnabled => IsOffline;

    /// <summary>
    /// Takes the meter offline. Its values are unknown until <see cref="BringOnline"/>, its counters go on.
    /// </summary>
    [Operation(Title = "Take Offline", Description = "The values are unknown until the meter is back online", Icon = "CloudOff", Position = 1)]
    public void TakeOffline() => SetOffline(true);

    /// <summary>
    /// Brings the meter back online.
    /// </summary>
    [Operation(Title = "Bring Online", Icon = "CloudDone", Position = 2)]
    public void BringOnline() => SetOffline(false);

    /// <summary>
    /// Sets what the meter measures, which is visible while it is online.
    /// </summary>
    /// <param name="power">The power in W.</param>
    /// <param name="importedEnergy">The counter in Wh of what flowed into the house.</param>
    /// <param name="exportedEnergy">The counter in Wh of the other direction, null when the meter has none.</param>
    internal void Apply(decimal power, decimal importedEnergy, decimal? exportedEnergy)
    {
        lock (_lock)
        {
            _reading = (power, decimal.Round(importedEnergy), exportedEnergy is { } energy ? decimal.Round(energy) : null);
            Publish();
        }
    }

    private void SetOffline(bool isOffline)
    {
        lock (_lock)
        {
            IsOffline = isOffline;
            Publish();
        }
    }

    private void Publish()
    {
        var reading = IsOffline ? null : _reading;
        MeasuredPower = reading?.Power;
        TotalImportedEnergy = reading?.ImportedEnergy;
        TotalExportedEnergy = reading?.ExportedEnergy;
    }
}
