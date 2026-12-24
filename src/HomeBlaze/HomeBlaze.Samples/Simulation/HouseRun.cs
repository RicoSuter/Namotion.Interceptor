using HomeBlaze.Samples.Charging;
using HomeBlaze.Samples.History;

namespace HomeBlaze.Samples.Simulation;

/// <summary>
/// Lets a simulated house live with the clock and shows its state on its devices.
/// </summary>
/// <remarks>Not thread-safe, apart from <see cref="WaitForHistoryAsync"/>.</remarks>
/// <param name="house">The house.</param>
/// <param name="timeProvider">The clock with the time zone of the house.</param>
internal sealed class HouseRun(SimulatedHouse house, TimeProvider timeProvider)
{
    private readonly HouseConfiguration _configuration = new(house);
    private readonly HouseHistory _history = new(house, timeProvider);

    private HouseState? _state;
    private DateTimeOffset _updatedAt;

    /// <summary>
    /// Why the house has no sample history although it should, or null.
    /// </summary>
    public string? SampleHistoryMessage { get; private set; }

    /// <summary>
    /// Waits for the history stores, as long as it makes sense.
    /// </summary>
    public Task WaitForHistoryAsync(CancellationToken cancellationToken) => _history.WaitUntilOpenAsync(cancellationToken);

    /// <summary>
    /// Lets the house live until now.
    /// </summary>
    /// <exception cref="ArgumentException">A setting is invalid. The message names it.</exception>
    public void Update()
    {
        var now = timeProvider.GetUtcNow();
        var devices = GetDevices();
        var model = CreateModel(devices);
        _state = _state is { } state
            ? model.Advance(state, state.Time + (now - _updatedAt) * (double)house.SpeedFactor, house.IsCloudy)
            : Start(model, devices, now);
        _updatedAt = now;

        var houseTime = _state.Time;
        devices.Apply(
            model.Options, _state, model.GetFlows(_state, house.IsCloudy), time => now - (houseTime - time) / (double)house.SpeedFactor);
        house.HouseTime = TimeZoneInfo.ConvertTime(_state.Time, timeProvider.LocalTimeZone);
        house.LastUpdated = now;
    }

    /// <summary>
    /// Changes a charger, which the next <see cref="Update"/> shows. Returns false when there is no such charger.
    /// </summary>
    public bool TryChangeCharger(string name, ChargerChange change)
    {
        if (_state is not { } state || !state.Chargers.TryGetValue(name, out var charger)
            || _configuration.Read(house.Chargers).Chargers.FirstOrDefault(candidate => candidate.Name == name) is not { } options)
        {
            return false;
        }

        _state = state with { Chargers = state.Chargers.SetItem(name, change(options, charger, state.Time)) };
        return true;
    }

    /// <summary>
    /// Creates the sample history of the house.
    /// </summary>
    /// <exception cref="ArgumentException">A setting is invalid. The message names it.</exception>
    /// <exception cref="InvalidOperationException">There is no room for samples, or it is not known yet whether there is. The message says why.</exception>
    public void CreateSampleHistory()
    {
        var devices = GetDevices();
        CreateSampleHistory(CreateModel(devices), devices);
    }

    private SampleHistoryPeriod CreateSampleHistory(HouseModel model, HouseDevices devices)
    {
        var period = _history.FindSamplePeriod();
        house.SampleHistory = _history.CreateSampleHistory(model, devices, period);
        SampleHistoryMessage = null;
        return period;
    }

    private HouseState Start(HouseModel model, HouseDevices devices, DateTimeOffset now)
    {
        var from = SampleHistoryPeriod.GetMidnight(now, -SampleHistoryPeriod.Days, timeProvider.LocalTimeZone);
        if (house.IsSampleHistoryEnabled)
        {
            try
            {
                from = CreateSampleHistory(model, devices).From.ToUniversalTime();
            }
            catch (InvalidOperationException exception)
            {
                SampleHistoryMessage = exception.Message;
            }
        }

        // The same days as in the sample history, so that the present continues it.
        return model.Advance(model.Start(from), now, isCloudy: false).WithoutEnergy();
    }

    // Reads the chargers once, because a new configuration can replace them at any time.
    private HouseDevices GetDevices() => new(house.GridMeter, house.ProductionMeter, house.HouseholdMeter, house.Battery, house.Chargers);

    private HouseModel CreateModel(HouseDevices devices) => new(_configuration.Read(devices.Chargers), timeProvider.LocalTimeZone);
}
