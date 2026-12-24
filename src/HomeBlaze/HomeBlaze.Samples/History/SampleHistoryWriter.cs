using HomeBlaze.Abstractions;
using HomeBlaze.History;
using HomeBlaze.History.InMemory;
using HomeBlaze.Samples.Simulation;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;

namespace HomeBlaze.Samples.History;

/// <summary>
/// Lets a house live in the past and keeps what history would have recorded of its devices.
/// </summary>
/// <param name="devices">The devices of the house.</param>
/// <param name="resolver">Resolves the paths of the devices.</param>
internal sealed class SampleHistoryWriter(HouseDevices devices, ISubjectPathResolver resolver)
{
    private const int MaximumJsonSize = 8192;

    /// <summary>
    /// Creates the history of a period. Returns it with the paths that it has values of.
    /// </summary>
    /// <param name="model">The house.</param>
    /// <param name="period">The time to fill.</param>
    /// <param name="housePath">The canonical path of the house. The history uses paths relative to it.</param>
    public (InMemoryHistoryStore Store, IReadOnlySet<string> Paths) Write(HouseModel model, SampleHistoryPeriod period, string housePath)
    {
        // The store covers the time from its creation until the time of its clock, so this clock lets it record the past.
        var clock = period.From;
        var length = period.Until - period.From;
        var store = new InMemoryHistoryStore(
            SampleHistoryStore.StorePriority, (int)Math.Ceiling(length.TotalMinutes) + 1, length + TimeSpan.FromDays(1), MaximumJsonSize, () => clock);

        var counterparts = devices.CreateCounterparts();
        var values = FindValues(counterparts, housePath);
        for (var state = model.Start(period.From).WithoutEnergy();
            state.Time < period.Until;
            state = model.Advance(state, state.Time.AddMinutes(1), isCloudy: false))
        {
            counterparts.Apply(model.Options, state, model.GetFlows(state, isCloudy: false), time => time);
            foreach (var value in values)
            {
                value.RecordChange(store, state.Time);
            }
        }

        clock = period.Until;
        return (store, values.Select(value => value.Path).ToHashSet(StringComparer.Ordinal));
    }

    // The devices know which of their properties history records, and their counterparts outside of the graph have the values of the past.
    private List<SampleValue> FindValues(HouseDevices counterparts, string housePath)
    {
        var values = new List<SampleValue>();
        AddValues(devices.GridMeter, counterparts.GridMeter);
        AddValues(devices.ProductionMeter, counterparts.ProductionMeter);
        AddValues(devices.HouseholdMeter, counterparts.HouseholdMeter);
        AddValues(devices.Battery, counterparts.Battery);
        foreach (var (name, charger) in devices.Chargers)
        {
            AddValues(charger, counterparts.Chargers[name]);
            AddValues(charger.Car, counterparts.Chargers[name].Car);
        }

        return values;

        void AddValues(IInterceptorSubject device, IInterceptorSubject counterpart)
        {
            foreach (var property in device.TryGetRegisteredSubject()?.Properties.Where(property => property.HasHistory()) ?? [])
            {
                var path = property.GetHistoryPath(resolver) is { } historyPath ? SampleHistoryStore.GetRelativePath(historyPath, housePath) : null;
                if (path is not null && counterpart.Properties[property.Name].GetValue is { } getValue)
                {
                    values.Add(new SampleValue(path, property.Type, () => getValue(counterpart)));
                }
            }
        }
    }

    private sealed class SampleValue(string path, Type type, Func<object?> getValue)
    {
        private object? _lastValue;
        private bool _isRecorded;

        public string Path => path;

        public void RecordChange(InMemoryHistoryStore store, DateTimeOffset time)
        {
            var value = getValue();
            if (!_isRecorded || !Equals(value, _lastValue))
            {
                store.Record(path, time, value, type);
                _lastValue = value;
                _isRecorded = true;
            }
        }
    }
}
