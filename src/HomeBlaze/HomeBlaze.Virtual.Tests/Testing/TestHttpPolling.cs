using System.Collections.Concurrent;
using HomeBlaze.Virtual.Http;
using HomeBlaze.Virtual.Model;
using HomeBlaze.Virtual.Runtime;
using HomeBlaze.Virtual.Validation;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Testing;
using Namotion.Interceptor.Tracking.Change;

namespace HomeBlaze.Virtual.Tests.Testing;

/// <summary>
/// An <see cref="HttpPolling"/> over the JSON entries of an attached subject, with fake answers and a fake time. The
/// sources are named "Meter" and "Modem".
/// </summary>
internal sealed class TestHttpPolling : IDisposable
{
    public const string Label = "/Devices/Test";
    public const string MeterUrl = "http://meter.local/status?token=secret";
    public const string ModemUrl = "http://modem.local/status";

    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(10);

    private readonly JsonEntryTestSubject _subject;
    private readonly VirtualRuntime _runtime;
    private readonly RecordingTimeProvider _time = new();

    public TestHttpPolling(IReadOnlyDictionary<string, VirtualProperty> properties, ILogger? logger = null)
    {
        var graph = new VirtualTestGraph();
        _runtime = new VirtualRuntime(graph.Resolver, _time, Logger);
        _subject = new JsonEntryTestSubject(properties, _runtime, new VirtualEntryRules("test subject", [], ["Meter", "Modem"]));
        graph.Add("Test", _subject);

        var client = new HttpClient(Handler) { Timeout = Timeout.InfiniteTimeSpan };
        Polling = new HttpPolling(new HttpSourceReader(client, _time), _time, logger ?? Logger);
    }

    public HttpPolling Polling { get; }

    public TestHttpHandler Handler { get; } = new();

    public FakeTimeProvider Time => _time;

    public RecordingLogger Logger { get; } = new();

    /// <summary>How long the loops wait after each read, in the order in which they began to wait.</summary>
    public IReadOnlyList<TimeSpan> Delays => _time.DueTimes.Where(dueTime => dueTime != RequestTimeout).ToArray();

    public static VirtualProperty Json(string query, string source = "Meter") =>
        new() { Json = query, Source = source, DataType = VirtualDataType.Number };

    /// <summary>Starts reading the sources, with the URL that belongs to each name.</summary>
    public void Start(params string[] sourceNames) =>
        Start(sourceNames.ToDictionary(name => name, name => new HttpSource { Url = name == "Meter" ? MeterUrl : ModemUrl }));

    public void Start(IReadOnlyDictionary<string, HttpSource> sources) => Polling.Start(Label, sources, _runtime.JsonEntries);

    public JsonEntry GetEntry(string path) => _runtime.JsonEntries.Single(entry => entry.Path == path);

    public object? Read(string name) => GetProperty(name).Metadata.GetValue!(_subject);

    public HttpSourceState GetState(string sourceName) => Polling.States.Single(state => state.Name == sourceName);

    /// <summary>Calls the action on every published change of the property, on the thread that publishes it.</summary>
    public IDisposable Observe(string name, Action<object?> onChange) =>
        GetProperty(name).SubscribeInline((in SubjectPropertyChange change) => onChange(change.GetNewValue<object?>()));

    /// <summary>
    /// Waits until that many reads since the creation were kept and published and their loops wait for the next one. The
    /// time can then be advanced, as the timers exist.
    /// </summary>
    public Task WaitForReadsAsync(int count) => AsyncTestHelpers.WaitUntilAsync(
        () => Delays.Count >= count, () => $"Expected {count} reads but there were {Delays.Count}.", pollInterval: TimeSpan.FromMilliseconds(5));

    /// <summary>Ends the loops.</summary>
    public void Dispose() => Polling.Stop();

    private PropertyReference GetProperty(string name) => _subject.TryGetRegisteredSubject()!.TryGetProperty(name)!.Reference;

    private sealed class RecordingTimeProvider : FakeTimeProvider
    {
        private readonly ConcurrentQueue<TimeSpan> _dueTimes = new();

        public IReadOnlyList<TimeSpan> DueTimes => _dueTimes.ToArray();

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            // Recorded once the timer exists, as advancing the time before does not fire it.
            var timer = base.CreateTimer(callback, state, dueTime, period);
            _dueTimes.Enqueue(dueTime);
            return timer;
        }
    }
}
