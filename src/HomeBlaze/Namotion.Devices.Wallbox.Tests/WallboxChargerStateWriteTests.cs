using System.Collections.Concurrent;
using System.Reactive.Concurrency;
using Namotion.Devices.Wallbox.Model;
using Namotion.Devices.Wallbox.Tests.Testing;
using Namotion.Interceptor;
using Namotion.Interceptor.Testing;
using Namotion.Interceptor.Tracking;
using Xunit;

namespace Namotion.Devices.Wallbox.Tests;

/// <summary>
/// The writes of the state of a charger: a change observer runs on the writing thread, and the writes are applied one after the other in the
/// order of their requests.
/// </summary>
public class WallboxChargerStateWriteTests
{
    [Fact]
    public async Task WhenAChangeObserverWaitsForACommand_ThenTheCommandCompletesAndItsStatusIsAppliedAfterwards()
    {
        // Arrange
        var statusReads = 0;
        var (charger, _) = await TestCharger.CreateAnsweredAsync(() =>
            Task.FromResult(Interlocked.Increment(ref statusReads) == 1 ? """{"status_id":194}""" : """{"status_id":182}"""));
        var isArmed = 1;
        charger.PropertyChanged += (_, change) =>
        {
            if (change.PropertyName == nameof(WallboxCharger.LastUpdated) && Interlocked.Exchange(ref isArmed, 0) == 1)
            {
                charger.PauseChargingAsync(CancellationToken.None).GetAwaiter().GetResult();
            }
        };

        // Act: the observer runs on the thread that applies the status of the poll.
        await DedicatedThreadTestHelpers.RunOnDedicatedThreadAsync(() => charger.PollAsync(CancellationToken.None).GetAwaiter().GetResult(), "poll")
            .WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(2, statusReads);
        Assert.Equal((WallboxChargerStatus.Paused, true), (charger.ChargerStatus, charger.IsPaused));
    }

    [Fact]
    public async Task WhenApplyingAQueuedStatusFails_ThenItsValuesAreClearedAndTheNextQueuedStatusIsApplied()
    {
        // Arrange: the poll, the pause and the resume read the limits in this order.
        int[] limits = [6, 10, 16];
        var statusReads = 0;
        var (charger, _) = await TestCharger.CreateAnsweredAsync(() => Task.FromResult(
            "{\"status_id\":194,\"config_data\":{\"max_charging_current\":" + limits[Interlocked.Increment(ref statusReads) - 1] + "}}"));
        var modelWrite = PropertyWriteHook.Attach(charger, nameof(WallboxCharger.Model));
        var limitChanges = new List<decimal?>();
        var isArmed = 1;
        charger.PropertyChanged += (_, change) =>
        {
            if (change.PropertyName == nameof(WallboxCharger.ChargingCurrentLimit))
            {
                limitChanges.Add(charger.ChargingCurrentLimit);
            }

            // Both commands return once their statuses are queued behind the one that is applied now.
            if (change.PropertyName == nameof(WallboxCharger.LastUpdated) && Interlocked.Exchange(ref isArmed, 0) == 1)
            {
                charger.PauseChargingAsync(CancellationToken.None).GetAwaiter().GetResult();
                modelWrite.RunAfterNextWrite(() => throw new InvalidOperationException("Write failed."));
                charger.ResumeChargingAsync(CancellationToken.None).GetAwaiter().GetResult();
            }
        };

        // Act
        await DedicatedThreadTestHelpers.RunOnDedicatedThreadAsync(() => charger.PollAsync(CancellationToken.None).GetAwaiter().GetResult(), "poll")
            .WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal([6m, 10m, null, 16m], limitChanges);
        Assert.Equal((true, 16m), (charger.IsConnected, charger.ChargingCurrentLimit));
        Assert.NotNull(charger.LastUpdated);
    }

    [Fact]
    public async Task WhenAPollAndACommandQueueTheirStatusesWhileAnotherIsApplied_ThenTheyAreAppliedInTheOrderOfTheirRequests()
    {
        // Arrange: the second status read belongs to the poll that the observer starts and answers once the command waits for it.
        var pollStatus = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var statusReads = 0;
        var (charger, _) = await TestCharger.CreateAnsweredAsync(() => Interlocked.Increment(ref statusReads) switch
        {
            1 => Task.FromResult("""{"status_id":194}"""),
            2 => pollStatus.Task,
            _ => Task.FromResult("""{"status_id":182}""")
        });
        var statuses = new List<WallboxChargerStatus>();
        var lastUpdatedValues = new List<DateTimeOffset?>();
        Task? poll = null;
        var isArmed = 1;
        charger.PropertyChanged += (_, change) =>
        {
            if (change.PropertyName == nameof(WallboxCharger.ChargerStatus))
            {
                statuses.Add(charger.ChargerStatus);
            }

            if (change.PropertyName == nameof(WallboxCharger.LastUpdated))
            {
                lastUpdatedValues.Add(charger.LastUpdated);
                if (Interlocked.Exchange(ref isArmed, 0) == 1)
                {
                    poll = charger.PollAsync(CancellationToken.None);
                    var command = charger.PauseChargingAsync(CancellationToken.None);
                    pollStatus.SetResult("""{"status_id":161}""");
                    command.GetAwaiter().GetResult();
                }
            }
        };

        // Act
        await DedicatedThreadTestHelpers.RunOnDedicatedThreadAsync(() => charger.PollAsync(CancellationToken.None).GetAwaiter().GetResult(), "poll")
            .WaitAsync(TestTimeouts.Default);
        await (poll ?? Task.CompletedTask).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.NotNull(poll);
        Assert.Equal([WallboxChargerStatus.Charging, WallboxChargerStatus.Ready, WallboxChargerStatus.Paused], statuses);
        Assert.Equal(3, lastUpdatedValues.Count);
        Assert.Equal(lastUpdatedValues.Order(), lastUpdatedValues);
    }

    [Fact]
    public async Task WhenAnObserverOfAnotherSubjectWaitsForACommand_ThenTheCommandCompletesAndItsStatusIsAppliedAfterwards()
    {
        // Arrange: the changes of all subjects of a context go through one lock, which the observer holds while it runs. The cloud answers once
        // the observer has the task of the command, so that the command cannot complete on the thread of the observer.
        var context = InterceptorSubjectContext.Create().WithFullPropertyTracking();
        var other = new WallboxChargingSession(context);
        var answer = new PendingAnswer();
        var (charger, _) = await TestCharger.CreateAnsweredAsync(() => Task.FromResult("""{"status_id":182}"""), sendCommand: answer.RequestAsync);
        ((IInterceptorSubject)charger).Context.AddFallbackContext(context);
        var hasWaited = false;
        using var subscription = context.GetPropertyChangeObservable(ImmediateScheduler.Instance).Subscribe(change =>
        {
            if (change.Property.Subject == other && change.Property.Name == nameof(WallboxChargingSession.AddedEnergy))
            {
                var sending = charger.PauseChargingAsync(CancellationToken.None);
                answer.Set("{}");
                sending.GetAwaiter().GetResult();
                hasWaited = true;
            }
        });

        // Act
        await DedicatedThreadTestHelpers.RunOnDedicatedThreadAsync(() => other.AddedEnergy = 1m, "write of the other subject")
            .WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.True(hasWaited);
        await AsyncTestHelpers.WaitUntilAsync(() => charger is { ChargerStatus: WallboxChargerStatus.Paused, IsPaused: true });
    }

    [Fact]
    public async Task WhenAnObserverHoldsTheLockOfTheChargerWhileItWaitsForACommand_ThenTheCommandCompletes()
    {
        // Arrange: with a context, a read of a property of the charger takes its lock.
        var (charger, _) = await TestCharger.CreateAnsweredAsync(() => Task.FromResult("""{"status_id":182}"""));
        var subject = (IInterceptorSubject)charger;
        _ = subject.Context;
        bool? hasCompleted = null;
        charger.PropertyChanged += (_, change) =>
        {
            if (change.PropertyName == nameof(WallboxCharger.Name))
            {
                // Bounded, so that the lock is released also when the command waits for it.
                lock (subject.SyncRoot)
                {
                    hasCompleted = charger.PauseChargingAsync(CancellationToken.None).Wait(TestTimeouts.Default);
                }
            }
        };

        // Act
        await DedicatedThreadTestHelpers.RunOnDedicatedThreadAsync(() => charger.Name = "Garage", "holder of the lock");

        // Assert
        Assert.True(hasCompleted);
        await AsyncTestHelpers.WaitUntilAsync(() => charger is { ChargerStatus: WallboxChargerStatus.Paused, IsPaused: true });
    }

    [Theory]
    [InlineData("pause", 194)]
    [InlineData("current", 194)]
    [InlineData("toggle-port", 194)]
    [InlineData("toggle-port", 182)]
    [InlineData("lock-port", 182)]
    [InlineData("unlock-port", 161)]
    public async Task WhenAnObserverWaitsForACommandAndBlocksTheContextOfItsThread_ThenTheCommandCompletes(string command, int statusId)
    {
        // Arrange: the command waits for the poll until the observer has its task, so that it cannot complete on the thread of the observer.
        var pollStatus = new PendingAnswer();
        var statusReads = 0;
        var (charger, handler) = await TestCharger.CreateAnsweredAsync(() =>
            Interlocked.Increment(ref statusReads) == 1 ? pollStatus.RequestAsync() : Task.FromResult("""{"status_id":180}"""));
        charger.ApplyStatus(new ChargerStatusResponse { StatusId = statusId });
        var poll = charger.PollAsync(CancellationToken.None);
        await pollStatus.Requested.WaitAsync(TestTimeouts.Default);
        charger.PropertyChanged += (_, change) =>
        {
            if (change.PropertyName == nameof(WallboxCharger.Name))
            {
                var sending = TestCharger.SendAsync(charger, command, CancellationToken.None);
                pollStatus.Set("""{"status_id":194}""");
                sending.GetAwaiter().GetResult();
            }
        };

        // Act
        await DedicatedThreadTestHelpers.RunOnDedicatedThreadAsync(() =>
        {
            SynchronizationContext.SetSynchronizationContext(new BlockedSynchronizationContext());
            charger.Name = "Garage";
        }, "blocked context").WaitAsync(TestTimeouts.Default);

        // Assert
        await poll.WaitAsync(TestTimeouts.Default);
        Assert.Single(handler.Requests, request => request.StartsWith("POST", StringComparison.Ordinal) || request.StartsWith("PUT", StringComparison.Ordinal));
        await AsyncTestHelpers.WaitUntilAsync(() => charger.ChargerStatus == WallboxChargerStatus.WaitingForCarDemand);
    }

    [Fact]
    public async Task WhenTheSerialNumberHasChangedAndBackAndTheValuesAreNotClearedYet_ThenANewCommandIsRefused()
    {
        // Arrange: the clearing stays queued while the observer runs.
        var (charger, handler) = await TestCharger.CreateAnsweredAsync(() => Task.FromResult("""{"status_id":194}"""));
        Exception? exception = null;
        DateTimeOffset? lastUpdatedAtRefusal = null;
        var isArmed = 1;
        charger.PropertyChanged += (_, change) =>
        {
            if (change.PropertyName == nameof(WallboxCharger.LastUpdated) && Interlocked.Exchange(ref isArmed, 0) == 1)
            {
                charger.SerialNumber = "670000";
                charger.SerialNumber = TestCharger.SerialNumber;
                exception = Record.Exception(() => charger.PauseChargingAsync(CancellationToken.None).GetAwaiter().GetResult());
                lastUpdatedAtRefusal = charger.LastUpdated;
            }
        };

        // Act
        await DedicatedThreadTestHelpers.RunOnDedicatedThreadAsync(() => charger.PollAsync(CancellationToken.None).GetAwaiter().GetResult(), "poll")
            .WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.NotNull(lastUpdatedAtRefusal);
        Assert.Contains($"{TestCharger.SerialNumber} has not answered yet", Assert.IsType<InvalidOperationException>(exception).Message);
        Assert.DoesNotContain(handler.Requests, request => request.StartsWith("POST", StringComparison.Ordinal));
    }

    [Fact]
    public async Task WhenTheSerialNumberChangesAndBackWhileACommandWaitsAndTheValuesAreNotClearedYet_ThenTheCommandIsRefused()
    {
        // Arrange: the clearing stays queued while the observer runs, and the command waits for the second poll.
        var pollStatus = new PendingAnswer();
        var statusReads = 0;
        var (charger, handler) = await TestCharger.CreateAnsweredAsync(() =>
            Interlocked.Increment(ref statusReads) == 2 ? pollStatus.RequestAsync() : Task.FromResult("""{"status_id":194}"""));
        Task? secondPoll = null;
        Exception? exception = null;
        DateTimeOffset? lastUpdatedAtRefusal = null;
        var isArmed = 1;
        charger.PropertyChanged += (_, change) =>
        {
            if (change.PropertyName == nameof(WallboxCharger.LastUpdated) && Interlocked.Exchange(ref isArmed, 0) == 1)
            {
                secondPoll = charger.PollAsync(CancellationToken.None);
                pollStatus.Requested.WaitAsync(TestTimeouts.Default).GetAwaiter().GetResult();
                var sending = charger.PauseChargingAsync(CancellationToken.None);
                charger.SerialNumber = "670000";
                charger.SerialNumber = TestCharger.SerialNumber;
                pollStatus.Set("""{"status_id":194}""");
                exception = Record.Exception(() => sending.GetAwaiter().GetResult());
                lastUpdatedAtRefusal = charger.LastUpdated;
            }
        };

        // Act
        await DedicatedThreadTestHelpers.RunOnDedicatedThreadAsync(() => charger.PollAsync(CancellationToken.None).GetAwaiter().GetResult(), "poll")
            .WaitAsync(TestTimeouts.Default);
        await (secondPoll ?? Task.CompletedTask).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.NotNull(lastUpdatedAtRefusal);
        Assert.Contains($"{TestCharger.SerialNumber} has not answered yet", Assert.IsType<InvalidOperationException>(exception).Message);
        Assert.DoesNotContain(handler.Requests, request => request.StartsWith("POST", StringComparison.Ordinal));
        Assert.Null(charger.LastUpdated);
    }

    [Theory]
    [InlineData("poll", 194)]
    [InlineData("pause", 194)]
    [InlineData("resume", 194)]
    [InlineData("current", 194)]
    [InlineData("lock", 194)]
    [InlineData("unlock", 194)]
    [InlineData("price", 194)]
    [InlineData("icp", 194)]
    [InlineData("ecosmart", 194)]
    [InlineData("reboot", 194)]
    [InlineData("firmware", 194)]
    [InlineData("toggle-port", 194)]
    [InlineData("lock-port", 182)]
    [InlineData("unlock-port", 194)]
    public async Task WhenAnOperationOrAPollRuns_ThenNoPropertyIsWrittenWhileARequestRuns(string operation, int statusId)
    {
        // Arrange: a change observer of a write under the request lock could not wait for an operation.
        var (charger, _) = await TestCharger.CreateAnsweredAsync(
            () => Task.FromResult("""{"status_id":182,"added_energy":1,"config_data":{"group_id":1,"charger_id":2}}"""),
            () => Task.FromResult("""{"data":[{"attributes":{"energy":1000}}]}"""));
        charger.ApplyStatus(new ChargerStatusResponse { StatusId = statusId });
        var writesWhileARequestRuns = new ConcurrentQueue<string>();
        var lastUpdatedWrites = 0;
        void CheckWrite(string propertyName)
        {
            if (charger.IsRequestRunning)
            {
                writesWhileARequestRuns.Enqueue(propertyName);
            }

            if (propertyName == nameof(WallboxCharger.LastUpdated))
            {
                Interlocked.Increment(ref lastUpdatedWrites);
            }
        }

        PropertyWriteObserver.Attach(charger, CheckWrite);
        PropertyWriteObserver.Attach(charger.Session, CheckWrite);

        // Act: a poll returns once its status and the total energy are applied, and a command before its status is.
        await (operation == "poll" ? charger.PollAsync(CancellationToken.None) : TestCharger.SendAsync(charger, operation, CancellationToken.None))
            .WaitAsync(TestTimeouts.Default);
        await AsyncTestHelpers.WaitUntilAsync(() => Volatile.Read(ref lastUpdatedWrites) > 0);

        // Assert
        Assert.Empty(writesWhileARequestRuns);
        Assert.Equal(operation == "poll", charger.TotalConsumedEnergy is not null);
    }

    [Fact]
    public async Task WhenAStatusIsAppliedAndCleared_ThenLastUpdatedIsWrittenLastAndClearedFirst()
    {
        // Arrange
        var (charger, _) = TestCharger.Create(() => Task.FromResult("""{"status_id":194}"""));
        var changes = new List<string?>();
        charger.PropertyChanged += (_, change) => changes.Add(change.PropertyName);

        // Act
        await charger.PollAsync(CancellationToken.None);
        var changesOfTheStatus = changes.ToArray();
        changes.Clear();
        charger.SerialNumber = "670000";
        var changesOfTheClear = changes.Where(propertyName => propertyName != nameof(WallboxCharger.SerialNumber)).ToArray();

        // Assert
        Assert.Contains(nameof(WallboxCharger.TotalConsumedEnergy), changesOfTheStatus);
        Assert.Equal(nameof(WallboxCharger.LastUpdated), changesOfTheStatus.Last());
        Assert.Contains(nameof(WallboxCharger.TotalConsumedEnergy), changesOfTheClear);
        Assert.Equal(nameof(WallboxCharger.LastUpdated), changesOfTheClear.First());
    }
}
