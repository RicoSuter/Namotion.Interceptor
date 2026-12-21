using System.Text.Json;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Common;
using HomeBlaze.History.Abstractions;
using HomeBlaze.Services;
using HomeBlaze.Services.Lifecycle;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Interceptor;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Tracking;
using Namotion.Interceptor.Tracking.Change;
using Namotion.Interceptor.Tracking.Lifecycle;

namespace HomeBlaze.History.Tests;

public class HistoryChangeRecorderTests
{
    public static TheoryData<string, object, string> RecordedJsonValues => new()
    {
        { nameof(RecorderTestSubject.Location), new GeoCoordinate(47.5, 8.25, 420.5), """{"latitude":47.5,"longitude":8.25,"altitude":420.5}""" },
        { nameof(RecorderTestSubject.Location), new GeoCoordinate(47.5, 8.25), """{"latitude":47.5,"longitude":8.25}""" },
        { nameof(RecorderTestSubject.Location), new GeoCoordinate(double.NaN, 8.25), """{"latitude":"NaN","longitude":8.25}""" },
        { nameof(RecorderTestSubject.Reading), new FieldValue(1.5), """{"x":1.5}""" },
        { nameof(RecorderTestSubject.Shape), new DerivedShape { A = 1, B = 2 }, """{"a":1}""" }
    };

    [Theory]
    [MemberData(nameof(RecordedJsonValues))]
    public async Task WhenHistorizableValueChanges_ThenEngineReceivesItsJsonElement(string propertyName, object value, string expectedJson)
    {
        // Arrange
        var (subject, engine, recorder) = CreateRecorder();

        // Act
        await recorder.RecordBatch(new[]
        {
            Change<object?>(subject, propertyName, value)
        });

        // Assert
        var sample = Assert.Single(engine.Samples);
        Assert.Equal(typeof(JsonElement), sample.Type);
        var element = Assert.IsType<JsonElement>(sample.Value);
        Assert.Equal(expectedJson, element.GetRawText());
    }

    [Fact]
    public async Task WhenCoordinateIsSetToNull_ThenEngineReceivesNullAsJsonValue()
    {
        // Arrange
        var (subject, engine, recorder) = CreateRecorder();

        // Act
        await recorder.RecordBatch(new[]
        {
            Change<GeoCoordinate?>(subject, nameof(RecorderTestSubject.Location), null)
        });

        // Assert
        var sample = Assert.Single(engine.Samples);
        Assert.Null(sample.Value);
        Assert.Equal(typeof(JsonElement), sample.Type);
    }

    [Fact]
    public async Task WhenScalarChanges_ThenEngineReceivesValueUnchanged()
    {
        // Arrange
        var (subject, engine, recorder) = CreateRecorder();

        // Act
        await recorder.RecordBatch(new[]
        {
            Change(subject, nameof(RecorderTestSubject.Temperature), 21.5)
        });

        // Assert
        var sample = Assert.Single(engine.Samples);
        Assert.Equal(21.5, sample.Value);
        Assert.Equal(typeof(double), sample.Type);
    }

    public static TheoryData<string, object> UnserializableValues => new()
    {
        { nameof(RecorderTestSubject.Broken), new UnserializableValue(typeof(int)) },
        { nameof(RecorderTestSubject.Throwing), new ThrowingValue() }
    };

    [Theory]
    [MemberData(nameof(UnserializableValues))]
    public async Task WhenValueCannotBeSerialized_ThenNullIsRecordedAndOthersAreRecorded(string propertyName, object value)
    {
        // Arrange
        var (subject, engine, recorder) = CreateRecorder();

        // Act
        await recorder.RecordBatch(new[]
        {
            Change<object?>(subject, propertyName, value),
            Change(subject, nameof(RecorderTestSubject.Temperature), 21.5)
        });

        // Assert
        Assert.Collection(engine.Samples,
            sample =>
            {
                Assert.Null(sample.Value);
                Assert.Equal(typeof(JsonElement), sample.Type);
            },
            sample => Assert.Equal(21.5, sample.Value));
    }

    [Fact]
    public async Task WhenValueCannotBeSerializedRepeatedly_ThenWarningIsLoggedOncePerPath()
    {
        // Arrange
        var (subject, resolver) = CreateGraph();
        var logger = new CountingLogger();
        var recorder = new HistoryChangeRecorder(new CapturingEngine(), resolver, logger);

        // Act
        await recorder.RecordBatch(new[]
        {
            Change<UnserializableValue?>(subject, nameof(RecorderTestSubject.Broken), new UnserializableValue(typeof(int))),
            Change<UnserializableValue?>(subject, nameof(RecorderTestSubject.Broken), new UnserializableValue(typeof(long))),
            Change<UnserializableValue?>(subject, nameof(RecorderTestSubject.OtherBroken), new UnserializableValue(typeof(int)))
        });

        // Assert
        Assert.Equal(2, logger.WarningCount);
    }

    [Fact]
    public async Task WhenPropertyIsNotHistorized_ThenChangeIsNotRecorded()
    {
        // Arrange
        var (subject, engine, recorder) = CreateRecorder();

        // Act
        await recorder.RecordBatch(new[]
        {
            Change(subject, nameof(RecorderTestSubject.Noise), 3.0)
        });

        // Assert
        Assert.Empty(engine.Samples);
    }

    [Fact]
    public async Task WhenSubjectMovesAndMovesBack_ThenEachChangeIsRecordedUnderItsCurrentPathAndEachMoveOnce()
    {
        // Arrange
        var (subject, _) = CreateGraph();
        var resolver = new SettablePathResolver { Path = "/Old" };
        var engine = new CapturingEngine();
        var recorder = new HistoryChangeRecorder(engine, resolver, NullLogger.Instance);
        var temperature = nameof(RecorderTestSubject.Temperature);

        // Act
        await recorder.RecordBatch(new[] { Change(subject, temperature, 1.0), Change(subject, temperature, 2.0) });
        resolver.Path = "/New";
        await recorder.RecordBatch(new[] { Change(subject, temperature, 3.0), Change(subject, temperature, 4.0) });
        resolver.Path = "/Old";
        await recorder.RecordBatch(new[] { Change(subject, temperature, 5.0) });

        // Assert
        Assert.Equal(
            ["/Old/Temperature", "/Old/Temperature", "/New/Temperature", "/New/Temperature", "/Old/Temperature"],
            engine.Samples.Select(sample => sample.Path));
        Assert.Equal(
            [("/Old/Temperature", "/New/Temperature"), ("/New/Temperature", "/Old/Temperature")],
            engine.Moves);
    }

    private static (RecorderTestSubject Subject, CapturingEngine Engine, HistoryChangeRecorder Recorder) CreateRecorder()
    {
        var (subject, resolver) = CreateGraph();
        var engine = new CapturingEngine();
        return (subject, engine, new HistoryChangeRecorder(engine, resolver, NullLogger.Instance));
    }

    private static (RecorderTestSubject Subject, SubjectPathResolver Resolver) CreateGraph()
    {
        var context = InterceptorSubjectContext.Create()
            .WithFullPropertyTracking()
            .WithRegistry()
            .WithParents()
            .WithLifecycle()
            .WithService<IPropertyLifecycleHandler>(
                () => new PropertyAttributeInitializer(),
                handler => handler is PropertyAttributeInitializer);

        var subject = new RecorderTestSubject(context);
        return (subject, new SubjectPathResolver(context, () => subject));
    }

    private static SubjectPropertyChange Change<TValue>(RecorderTestSubject subject, string propertyName, TValue newValue) =>
        SubjectPropertyChange.Create(
            subject.TryGetRegisteredSubject()!.TryGetProperty(propertyName)!.Reference,
            ChangeOrigin.Local,
            DateTimeOffset.UnixEpoch,
            null,
            default(TValue),
            newValue);

    private sealed class CapturingEngine : IHistoryRecorder
    {
        public List<(string Path, object? Value, Type Type)> Samples { get; } = [];

        public bool TryRecord(string propertyPath, DateTimeOffset timestamp, object? value, Type propertyType)
        {
            Samples.Add((propertyPath, value, propertyType));
            return true;
        }

        public List<(string FromPath, string ToPath)> Moves { get; } = [];

        public void RecordMove(DateTimeOffset timestamp, string fromPath, string toPath)
        {
            Moves.Add((fromPath, toPath));
        }
    }

    private sealed class SettablePathResolver : ISubjectPathResolver
    {
        public required string Path { get; set; }

        public string? GetPath(IInterceptorSubject subject, PathStyle style) => Path;

        public IReadOnlyList<string> GetPaths(IInterceptorSubject subject, PathStyle style) => [Path];

        public IInterceptorSubject? ResolveSubject(string path, PathStyle style, IInterceptorSubject? relativeTo = null) => null;
    }

    private sealed class CountingLogger : ILogger
    {
        public int WarningCount { get; private set; }

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel == LogLevel.Warning)
            {
                WarningCount++;
            }
        }
    }
}

[InterceptorSubject]
public partial class RecorderTestSubject
{
    [State]
    public partial GeoCoordinate? Location { get; set; }

    [State]
    public partial double Temperature { get; set; }

    [State]
    public partial UnserializableValue? Broken { get; set; }

    [State]
    public partial UnserializableValue? OtherBroken { get; set; }

    [State]
    public partial ThrowingValue? Throwing { get; set; }

    [State(IsHistorized = false)]
    public partial double Noise { get; set; }

    [State]
    public partial FieldValue? Reading { get; set; }

    [State]
    public partial HistorizableShape? Shape { get; set; }
}

[Historizable]
public readonly struct FieldValue
{
    public FieldValue(double x)
    {
        X = x;
    }

    public readonly double X;
}

/// <summary>Historizable, but System.Text.Json refuses to serialize a <see cref="System.Type"/> member.</summary>
[Historizable]
public readonly record struct UnserializableValue(Type Kind);

/// <summary>Historizable, while a derived type adds a member that only the declared type's shape leaves out.</summary>
[Historizable]
public class HistorizableShape
{
    public int A { get; init; }
}

public sealed class DerivedShape : HistorizableShape
{
    public int B { get; init; }
}

[Historizable]
public sealed class ThrowingValue
{
    public int Count => throw new InvalidOperationException("broken");
}
