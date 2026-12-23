using System.Collections.Immutable;
using HomeBlaze.Virtual.Dictionaries;
using HomeBlaze.Virtual.Http;
using HomeBlaze.Virtual.Json;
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

    public static readonly TimeSpan Minute = TimeSpan.FromMinutes(1);
    public static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(30);

    private readonly VirtualTestGraph _graph;
    private readonly JsonEntryTestSubject _subject;
    private readonly VirtualRuntime _runtime;
    private readonly RecordingTimeProvider _time;

    public TestHttpPolling(IReadOnlyDictionary<string, VirtualProperty> properties, ILogger? logger = null)
    {
        _graph = new VirtualTestGraph();
        _time = _graph.TimeProvider;
        _runtime = new VirtualRuntime(_graph.Resolver, _graph.TimeProvider, Logger);
        _subject = new JsonEntryTestSubject(properties, _runtime, new VirtualEntryRules("test subject", [], ["Meter", "Modem"]));
        _graph.Add("Test", _subject);

        var client = new HttpClient(Handler) { Timeout = Timeout.InfiniteTimeSpan };
        Polling = new HttpPolling(new HttpSourceReader(client, _time), _time, logger ?? Logger);
    }

    public HttpPolling Polling { get; }

    public TestHttpHandler Handler { get; } = new();

    public FakeTimeProvider Time => _time;

    public RecordingLogger Logger { get; } = new();

    /// <summary>How long the loops wait after each read, in the order in which they began to wait.</summary>
    public IReadOnlyList<TimeSpan> Delays => _time.ReadDelays;

    /// <summary>Asserts that the condition stays false for a short time; only for checks that something does not happen.</summary>
    public static Task AssertStaysFalseAsync(Func<bool> condition) => Assert.ThrowsAsync<TimeoutException>(
        () => AsyncTestHelpers.WaitUntilAsync(condition, TimeSpan.FromMilliseconds(200), TimeSpan.FromMilliseconds(5)));

    public static VirtualProperty JsonNumber(string query, string source = "Meter") =>
        new() { Json = query, Source = source, DataType = VirtualDataType.Number };

    /// <summary>Starts reading the sources, with the URL that belongs to each name.</summary>
    public void Start(params string[] sourceNames) =>
        Start(sourceNames.ToDictionary(name => name, name => new HttpSource { Url = name == "Meter" ? MeterUrl : ModemUrl }));

    public void Start(IReadOnlyDictionary<string, HttpSource> sources) =>
        Polling.Start(Label, sources, [.. _runtime.JsonEntries], [.. _runtime.JsonDictionaries], readSources: true);

    /// <summary>Starts reading the sources into the entries and dictionaries instead of those of the subject.</summary>
    public void Start(IReadOnlyDictionary<string, HttpSource> sources, ImmutableArray<JsonEntry> entries, ImmutableArray<JsonDictionary> dictionaries) =>
        Polling.Start(Label, sources, entries, dictionaries, readSources: true);

    /// <summary>Creates an entry of the property with any data type, also one that the validator would reject.</summary>
    public JsonEntry CreateEntry(string name, string query, VirtualDataType dataType, string source = "Meter")
    {
        Assert.True(JsonQuery.TryParse(query, null, out var parsed, out _));
        return new JsonEntry(GetProperty(name), name, source, parsed, dataType);
    }

    public JsonEntry GetEntry(string path) => _runtime.JsonEntries.Single(entry => entry.Path == path);

    public object? Read(string name) => GetProperty(name).Metadata.GetValue!(_subject);

    /// <summary>Reads the property at the path below the subject, such as Channels[1]/Snr; null also while it does not resolve.</summary>
    public object? TryReadPath(string path) => _graph.TryRead("/Test/" + path);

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
}
