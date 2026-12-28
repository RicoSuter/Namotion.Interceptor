using HomeBlaze.Services;
using HomeBlaze.Services.Lifecycle;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Tracking;
using Namotion.Interceptor.Tracking.Change;
using Namotion.Interceptor.Tracking.Lifecycle;

namespace HomeBlaze.History.Tests;

public class HistoryStartingValueRecorderTests
{
    private static readonly DateTimeOffset Start = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

    private readonly IInterceptorSubjectContext _context = InterceptorSubjectContext.Create()
        .WithFullPropertyTracking()
        .WithRegistry()
        .WithParents()
        .WithLifecycle()
        .WithService<IPropertyLifecycleHandler>(
            () => new PropertyAttributeInitializer(),
            handler => handler is PropertyAttributeInitializer);

    private readonly CapturingHistoryRecorder _engine = new();
    private readonly StartingValueTestSubject _root;
    private DateTimeOffset _now = Start;

    public HistoryStartingValueRecorderTests()
    {
        _root = new StartingValueTestSubject(_context);
    }

    [Fact]
    public void WhenRecordingStarts_ThenValuesThatWereSetBeforeAreRecordedAtTheStart()
    {
        // Arrange
        SetAt(Start.AddHours(-1), () => _root.IsPluggedIn = false);
        using var recorder = CreateRecorder();

        // Act
        recorder.RecordPending();

        // Assert
        Assert.Equal((false, Start), GetSample("/IsPluggedIn"));
    }

    [Fact]
    public void WhenAValueChangesAfterTheStart_ThenItIsRecordedAtTheTimeOfItsChange()
    {
        // Arrange
        using var recorder = CreateRecorder();
        SetAt(Start.AddSeconds(3), () => _root.IsPluggedIn = true);

        // Act
        recorder.RecordPending();

        // Assert: at the time of the change that the store records as well, so it stays one sample.
        Assert.Equal((true, Start.AddSeconds(3)), GetSample("/IsPluggedIn"));
    }

    [Fact]
    public void WhenAValueWasNeverSet_ThenItIsNotRecorded()
    {
        // Arrange
        using var recorder = CreateRecorder();

        // Act
        recorder.RecordPending();

        // Assert
        Assert.DoesNotContain(_engine.Samples, sample => sample.Path is "/Temperature" or "/IsConnected" or "/IsPluggedIn");
    }

    [Fact]
    public void WhenAValueIsNull_ThenItIsNotRecorded()
    {
        // Arrange
        _root.IsPluggedIn = true;
        _root.IsPluggedIn = null;
        using var recorder = CreateRecorder();

        // Act
        recorder.RecordPending();

        // Assert
        Assert.DoesNotContain(_engine.Samples, sample => sample.Path is "/IsPluggedIn" or "/DoubledTemperature");
    }

    [Fact]
    public void WhenADerivedValueIsKnown_ThenItIsRecordedAndOneThatThrowsIsNot()
    {
        // Arrange
        _root.Temperature = 21;
        using var recorder = CreateRecorder();

        // Act
        recorder.RecordPending();

        // Assert
        Assert.Equal(42.0, GetSample("/DoubledTemperature").Value);
        Assert.DoesNotContain(_engine.Samples, sample => sample.Path == "/Broken");
    }

    [Fact]
    public void WhenHistoryNeverReceivesChangesOfAProperty_ThenItsValueIsNotRecorded()
    {
        // Arrange
        _root.Noise = 3;
        using var recorder = CreateRecorder();

        // Act
        recorder.RecordPending();

        // Assert
        Assert.DoesNotContain(_engine.Samples, sample => sample.Path is "/Noise" or "/Untracked");
    }

    [Fact]
    public void WhenASubjectIsAttachedLater_ThenItsValuesAreRecordedAtTheAttach()
    {
        // Arrange
        using var recorder = CreateRecorder();
        recorder.RecordPending();
        _engine.Samples.Clear();
        var child = new StartingValueTestSubject { Temperature = 21 };
        _now = Start.AddMinutes(5);

        // Act
        _root.Child = child;
        recorder.RecordPending();

        // Assert
        Assert.Equal((21.0, Start.AddMinutes(5)), GetSample("/Child/Temperature"));
        Assert.All(_engine.Samples, sample => Assert.StartsWith("/Child/", sample.Path));
    }

    [Fact]
    public void WhenASubjectWasFilledBeforeItsAttach_ThenOnlyTheValuesThatWereSetForSureAreRecorded()
    {
        // Arrange: these writes leave no timestamp, so a value that is still the default of its type may never have been set.
        using var recorder = CreateRecorder();
        var child = new StartingValueTestSubject { Temperature = 21, IsPluggedIn = false, IsConnected = false };

        // Act
        _root.Child = child;
        recorder.RecordPending();

        // Assert
        Assert.Equal((21.0, Start), GetSample("/Child/Temperature"));
        Assert.Equal((false, Start), GetSample("/Child/IsPluggedIn"));
        Assert.DoesNotContain(_engine.Samples, sample => sample.Path == "/Child/IsConnected");
    }

    [Fact]
    public void WhenASubjectGetsItsPathAfterItsAttach_ThenItsValuesAreRecordedThen()
    {
        // Arrange
        var child = new StartingValueTestSubject(_context);
        SetAt(Start.AddHours(-1), () => child.Temperature = 21);
        using var recorder = CreateRecorder();
        recorder.RecordPending();
        var wasRecordedWithoutPath = _engine.Samples.Any(sample => Equals(sample.Value, 21.0));

        // Act
        _root.Child = child;
        recorder.RecordPending();
        recorder.RecordPending();

        // Assert
        Assert.False(wasRecordedWithoutPath);
        Assert.Equal((21.0, Start), GetSample("/Child/Temperature"));
    }

    [Fact]
    public void WhenASubjectIsRemovedBeforeItsValuesAreRecorded_ThenNothingIsRecorded()
    {
        // Arrange
        using var recorder = CreateRecorder();
        recorder.RecordPending();
        _engine.Samples.Clear();
        _root.Child = new StartingValueTestSubject { Temperature = 21 };
        _root.Child = null;

        // Act
        recorder.RecordPending();

        // Assert
        Assert.Empty(_engine.Samples);
    }

    [Fact]
    public void WhenRecordingHasEnded_ThenASubjectThatIsAttachedIsNotRecorded()
    {
        // Arrange
        var recorder = CreateRecorder();
        recorder.RecordPending();
        _engine.Samples.Clear();

        // Act
        recorder.Dispose();
        _root.Child = new StartingValueTestSubject { Temperature = 21 };
        recorder.RecordPending();

        // Assert
        Assert.Empty(_engine.Samples);
    }

    private static void SetAt(DateTimeOffset timestamp, Action write)
    {
        using (SubjectChangeContext.WithChangedTimestamp(timestamp))
        {
            write();
        }
    }

    private HistoryStartingValueRecorder CreateRecorder()
    {
        var resolver = new SubjectPathResolver(_context, () => _root);
        return new HistoryStartingValueRecorder(_context, new HistoryChangeRecorder(_engine, resolver, NullLogger.Instance), () => _now);
    }

    private (object? Value, DateTimeOffset Timestamp) GetSample(string path)
    {
        var sample = Assert.Single(_engine.Samples, sample => sample.Path == path);
        return (sample.Value, sample.Timestamp);
    }
}
