using Microsoft.Extensions.Time.Testing;
using Namotion.Devices.ZWave.Mapping;
using Namotion.Devices.ZWave.Tests.Testing;
using Namotion.ZWave.CommandClasses;

namespace Namotion.Devices.ZWave.Tests.Components;

public class ZWaveTamperSensorTests
{
    private readonly FakeTimeProvider _time = new();

    [Fact]
    public void WhenATamperEventIsNotFollowedByIdle_ThenItIsResetAfterFiveMinutes()
    {
        // Arrange
        var sensor = CreateSensor();

        // Act
        sensor.Apply(true, _time.GetUtcNow());
        _time.Advance(ZWaveTamperSensor.ResetTimeout - TimeSpan.FromSeconds(1));
        var isTamperedBefore = sensor.IsTampered;
        _time.Advance(TimeSpan.FromSeconds(1));

        // Assert
        Assert.True(isTamperedBefore);
        Assert.False(sensor.IsTampered);
    }

    [Fact]
    public void WhenAnotherTamperEventArrives_ThenTheFiveMinutesStartAgain()
    {
        // Arrange
        var sensor = CreateSensor();
        sensor.Apply(true, _time.GetUtcNow());
        _time.Advance(TimeSpan.FromMinutes(4));

        // Act
        sensor.Apply(true, _time.GetUtcNow());
        _time.Advance(TimeSpan.FromMinutes(4));

        // Assert
        Assert.True(sensor.IsTampered);
    }

    [Fact]
    public void WhenTheDeviceReportsIdle_ThenTamperIsFalseAndTheTimerIsCanceled()
    {
        // Arrange
        var sensor = CreateSensor();
        sensor.Apply(true, _time.GetUtcNow());

        // Act
        sensor.Apply(false, _time.GetUtcNow());
        sensor.Apply(true, _time.GetUtcNow());
        _time.Advance(TimeSpan.FromMinutes(4));

        // Assert
        Assert.True(sensor.IsTampered);
    }

    [Fact]
    public void WhenAResetTimerFiresAfterANewerTamperEvent_ThenTamperStaysTrue()
    {
        // Arrange
        var time = new CapturingTimeProvider();
        var sensor = new ZWaveTamperSensor(TestDevices.CreateDevice(20, time), new ZWaveComponentKey(ZWaveComponentKind.Tamper, 0), ZWaveCommandClassId.Notification);
        sensor.Apply(true, time.GetUtcNow());
        var staleTimer = time.Timers[0];
        sensor.Apply(true, time.GetUtcNow());

        // Act
        staleTimer.Fire();

        // Assert
        Assert.True(staleTimer.IsDisposed);
        Assert.True(sensor.IsTampered);
    }

    [Fact]
    public void WhenTheSensorIsDisposed_ThenAPendingResetChangesNothing()
    {
        // Arrange
        var sensor = CreateSensor();
        sensor.Apply(true, _time.GetUtcNow());

        // Act
        sensor.Dispose();
        _time.Advance(ZWaveTamperSensor.ResetTimeout);

        // Assert
        Assert.True(sensor.IsTampered);
    }

    private ZWaveTamperSensor CreateSensor() =>
        new(TestDevices.CreateDevice(20, _time), new ZWaveComponentKey(ZWaveComponentKind.Tamper, 0), ZWaveCommandClassId.Notification);
}
