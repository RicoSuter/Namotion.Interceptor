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
    public void WhenDerivedValuesAreRecorded_ThenOneThatThrowsOrMayComeFromUnsetInputsIsNot()
    {
        // Arrange
        _root.Temperature = 21;
        using var recorder = CreateRecorder();

        // Act
        recorder.RecordPending();

        // Assert
        Assert.Equal(42.0, GetSample("/DoubledTemperature").Value);
        Assert.DoesNotContain(_engine.Samples, sample => sample.Path is "/Broken" or "/IsHot");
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
    public void WhenASubjectIsAttachedLater_ThenTheValuesThatWereSetForSureAreRecordedAtTheAttach()
    {
        // Arrange: these writes leave no timestamp, so a value that is still the default of its type may never have been set.
        using var recorder = CreateRecorder();
        var child = new StartingValueTestSubject { Temperature = 21, IsPluggedIn = false, IsConnected = false };
        _now = Start.AddMinutes(5);

        // Act
        _root.Child = child;
        recorder.RecordPending();

        // Assert
        Assert.Equal((21.0, _now), GetSample("/Child/Temperature"));
        Assert.Equal((false, _now), GetSample("/Child/IsPluggedIn"));
        Assert.DoesNotContain(_engine.Samples, sample => sample.Path == "/Child/IsConnected");
    }

    [Fact]
    public void WhenASubjectGetsItsPathAfterItsAttach_ThenItsValuesAreRecordedFromTheLastCallWithoutAPath()
    {
        // Arrange
        var child = new StartingValueTestSubject(_context);
        SetAt(Start.AddHours(-1), () => child.Temperature = 21);
        using var recorder = CreateRecorder();
        _now = Start.AddMinutes(5);
        recorder.RecordPending();
        var wasRecordedWithoutPath = _engine.Samples.Any(sample => Equals(sample.Value, 21.0));

        // Act
        _root.Child = child;
        _now = Start.AddMinutes(6);
        recorder.RecordPending();
        recorder.RecordPending();

        // Assert
        Assert.False(wasRecordedWithoutPath);
        Assert.Equal((21.0, Start.AddMinutes(5)), GetSample("/Child/Temperature"));
    }

    [Fact]
    public async Task WhenASourceReportsAValueThatItMeasuredBeforeTheStart_ThenItIsRecordedAtItsTimeAndAtTheStart()
    {
        // Arrange
        var changeRecorder = CreateChangeRecorder();
        using var recorder = CreateRecorder(changeRecorder);
        recorder.RecordPending();
        var measuredAt = Start.AddMinutes(-20);

        // Act
        await changeRecorder.RecordBatch(new[]
        {
            SubjectPropertyChange.Create(
                _root.TryGetRegisteredSubject()!.TryGetProperty(nameof(StartingValueTestSubject.Temperature))!.Reference,
                ChangeOrigin.Local, measuredAt, null, 0.0, 21.0)
        });

        // Assert
        Assert.Equal(
            [("/Temperature", (object?)21.0, measuredAt), ("/Temperature", 21.0, Start)],
            _engine.Samples.Where(sample => sample.Path == "/Temperature").Select(sample => (sample.Path, sample.Value, sample.Timestamp)));
    }

    [Fact]
    public void WhenAMaximumCountIsGiven_ThenTheRestIsRecordedByTheNextCalls()
    {
        // Arrange
        _root.Temperature = 21;
        _root.Child = new StartingValueTestSubject { Temperature = 22 };
        using var recorder = CreateRecorder();

        // Act
        var hasMore = recorder.RecordPending(maximumCount: 1);
        var countAfterFirstCall = _engine.Samples.Count(sample => sample.Path.EndsWith("/Temperature"));
        var hasMoreAfterSecondCall = recorder.RecordPending(maximumCount: 1);

        // Assert
        Assert.True(hasMore);
        Assert.Equal(1, countAfterFirstCall);
        Assert.False(hasMoreAfterSecondCall);
        Assert.Equal(2, _engine.Samples.Count(sample => sample.Path.EndsWith("/Temperature")));
    }

    [Fact]
    public void WhenASubjectIsRemovedBeforeItsValuesAreRecorded_ThenNothingIsRecorded()
    {
        // Arrange
        using var recorder = CreateRecorder();
        _root.Child = new StartingValueTestSubject { Temperature = 21 };
        _root.Child = null;

        // Act
        recorder.RecordPending();

        // Assert
        Assert.DoesNotContain(_engine.Samples, sample => sample.Path.StartsWith("/Child/"));
    }

    [Fact]
    public void WhenRecordingHasEnded_ThenASubjectThatIsAttachedIsNotRecorded()
    {
        // Arrange
        var recorder = CreateRecorder();

        // Act
        recorder.Dispose();
        _root.Child = new StartingValueTestSubject { Temperature = 21 };
        recorder.RecordPending();

        // Assert
        Assert.DoesNotContain(_engine.Samples, sample => sample.Path.StartsWith("/Child/"));
    }

    private static void SetAt(DateTimeOffset timestamp, Action write)
    {
        using (SubjectChangeContext.WithChangedTimestamp(timestamp))
        {
            write();
        }
    }

    private HistoryChangeRecorder CreateChangeRecorder() =>
        new(_engine, new SubjectPathResolver(_context, () => _root), NullLogger.Instance);

    private HistoryStartingValueRecorder CreateRecorder(HistoryChangeRecorder? changeRecorder = null) =>
        new(_context, changeRecorder ?? CreateChangeRecorder(), () => _now);

    private (object? Value, DateTimeOffset Timestamp) GetSample(string path)
    {
        var sample = Assert.Single(_engine.Samples, sample => sample.Path == path);
        return (sample.Value, sample.Timestamp);
    }
}
