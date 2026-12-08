using System.Text.Json;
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
    [Theory]
    [InlineData(420.5, """{"latitude":47.5,"longitude":8.25,"altitude":420.5}""")]
    [InlineData(null, """{"latitude":47.5,"longitude":8.25}""")]
    public async Task WhenCoordinateChanges_ThenEngineReceivesCamelCaseJsonElementWithoutNullMembers(double? altitude, string expectedJson)
    {
        // Arrange
        var (subject, resolver) = CreateGraph();
        var engine = new CapturingEngine();
        var recorder = new HistoryChangeRecorder(engine, resolver, NullLogger.Instance);

        // Act
        await recorder.RecordBatch(new[]
        {
            Change<GeoCoordinate?>(subject, nameof(RecorderTestSubject.Location), new GeoCoordinate(47.5, 8.25, altitude))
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
        var (subject, resolver) = CreateGraph();
        var engine = new CapturingEngine();
        var recorder = new HistoryChangeRecorder(engine, resolver, NullLogger.Instance);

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
        var (subject, resolver) = CreateGraph();
        var engine = new CapturingEngine();
        var recorder = new HistoryChangeRecorder(engine, resolver, NullLogger.Instance);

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
        var (subject, resolver) = CreateGraph();
        var engine = new CapturingEngine();
        var recorder = new HistoryChangeRecorder(engine, resolver, NullLogger.Instance);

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
    public async Task WhenValueHasNaN_ThenNaNIsRecordedAsString()
    {
        // Arrange
        var (subject, resolver) = CreateGraph();
        var engine = new CapturingEngine();
        var recorder = new HistoryChangeRecorder(engine, resolver, NullLogger.Instance);

        // Act
        await recorder.RecordBatch(new[]
        {
            Change<GeoCoordinate?>(subject, nameof(RecorderTestSubject.Location), new GeoCoordinate(double.NaN, 8.25))
        });

        // Assert
        var element = Assert.IsType<JsonElement>(Assert.Single(engine.Samples).Value);
        Assert.Equal("""{"latitude":"NaN","longitude":8.25}""", element.GetRawText());
    }

    [Fact]
    public async Task WhenValueHasPublicFields_ThenFieldsAreRecorded()
    {
        // Arrange
        var (subject, resolver) = CreateGraph();
        var engine = new CapturingEngine();
        var recorder = new HistoryChangeRecorder(engine, resolver, NullLogger.Instance);

        // Act
        await recorder.RecordBatch(new[]
        {
            Change<FieldValue?>(subject, nameof(RecorderTestSubject.Reading), new FieldValue(1.5))
        });

        // Assert
        var element = Assert.IsType<JsonElement>(Assert.Single(engine.Samples).Value);
        Assert.Equal("""{"x":1.5}""", element.GetRawText());
    }

    [Fact]
    public async Task WhenPropertyIsNotHistorized_ThenChangeIsNotRecorded()
    {
        // Arrange
        var (subject, resolver) = CreateGraph();
        var engine = new CapturingEngine();
        var recorder = new HistoryChangeRecorder(engine, resolver, NullLogger.Instance);

        // Act
        await recorder.RecordBatch(new[]
        {
            Change(subject, nameof(RecorderTestSubject.Noise), 3.0)
        });

        // Assert
        Assert.Empty(engine.Samples);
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

        public void RecordMove(DateTimeOffset timestamp, string fromPath, string toPath)
        {
        }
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

[Historizable]
public sealed class ThrowingValue
{
    public int Count => throw new InvalidOperationException("broken");
}
