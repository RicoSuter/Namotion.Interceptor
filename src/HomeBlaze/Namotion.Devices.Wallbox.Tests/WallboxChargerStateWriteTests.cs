using Namotion.Devices.Wallbox.Model;
using Namotion.Devices.Wallbox.Tests.Testing;
using Namotion.Interceptor.Testing;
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
}
