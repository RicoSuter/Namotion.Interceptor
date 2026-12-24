using HomeBlaze.History.Abstractions;
using HomeBlaze.Services;
using HomeBlaze.Services.Lifecycle;
using Microsoft.Extensions.Hosting;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Testing;
using Namotion.Interceptor.Tracking;
using Namotion.Interceptor.Tracking.Lifecycle;

namespace HomeBlaze.Samples.Tests.Testing;

/// <summary>A graph with a clock at noon and a history that has recorded the last second, in which houses run.</summary>
internal sealed class HouseTestHost : IAsyncDisposable
{
    public const string DayCar = "Day";

    private readonly List<IHostedService> _started = [];

    public HouseTestHost()
    {
        Time.SetLocalTimeZone(TimeZoneInfo.Utc);
        Context = InterceptorSubjectContext.Create()
            .WithFullPropertyTracking()
            .WithRegistry()
            .WithParents()
            .WithService<IPropertyLifecycleHandler>(() => new PropertyAttributeInitializer(), handler => handler is PropertyAttributeInitializer);
        Root = new TestRoot(Context);
        Resolver = new SubjectPathResolver(Context, () => Root);
        Context.AddService(Resolver);
        History.CoverageRanges = [new HistoryCoverage(Now.AddSeconds(-1), Now)];
        Add("History", History);
    }

    public CountingTimeProvider Time { get; } = new(new DateTimeOffset(2026, 4, 13, 12, 0, 0, TimeSpan.Zero));

    public DateTimeOffset Now => Time.GetUtcNow();

    public IInterceptorSubjectContext Context { get; }

    public TestRoot Root { get; }

    public SubjectPathResolver Resolver { get; }

    public TestHistory History { get; } = new();

    public ErrorLogger<SimulatedHouse> Logger { get; } = new();

    /// <summary>Attaches the subject under <c>/name</c>.</summary>
    public void Add(string name, IInterceptorSubject subject) =>
        Root.Children = new Dictionary<string, IInterceptorSubject>(Root.Children) { [name] = subject };

    /// <summary>Creates a house whose car is at home from 11:30 to 17:00 and wants 30 kWh.</summary>
    public SimulatedHouse CreateHouse() => new(Time, Logger)
    {
        Name = "House",
        Chargers = new Dictionary<string, SimulatedCharger>
        {
            [DayCar] = new() { ArrivalTime = new TimeOnly(11, 30), DepartureTime = new TimeOnly(17, 0), DailyEnergy = 30m }
        }
    };

    /// <summary>Attaches a house under <c>/House</c> and waits until it has finished its first update.</summary>
    public async Task<SimulatedHouse> StartHouseAsync(SimulatedHouse? house = null, string name = "House")
    {
        house ??= CreateHouse();
        Add(name, house);
        await RunUpdateAsync(() => StartAsync(house));
        return house;
    }

    public async Task StartAsync(IHostedService service)
    {
        _started.Add(service);
        await service.StartAsync(CancellationToken.None);
    }

    /// <summary>Advances the time and waits until the only started house has finished the update that this causes.</summary>
    public Task AdvanceAsync(TimeSpan time) => RunUpdateAsync(() =>
    {
        Time.Advance(time);
        return Task.CompletedTask;
    });

    public async ValueTask DisposeAsync()
    {
        foreach (var service in _started)
        {
            await service.StopAsync(CancellationToken.None);
        }
    }

    /// <summary>Does something that causes one update of a started service and waits until it is finished, while all others wait for the time.</summary>
    public async Task RunUpdateAsync(Func<Task> action)
    {
        var timerCount = Time.TimerCount;
        await action();
        await AsyncTestHelpers.WaitUntilAsync(() => Time.TimerCount > timerCount, pollInterval: TimeSpan.FromMilliseconds(5));
    }
}
