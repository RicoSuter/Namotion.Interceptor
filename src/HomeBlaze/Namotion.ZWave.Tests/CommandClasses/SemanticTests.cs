using System.Reflection;
using Namotion.ZWave.CommandClasses;
using Namotion.ZWave.Tests.CommandClasses.Generated;

namespace Namotion.ZWave.Tests.CommandClasses;

public class SemanticTests
{
    [Fact]
    public void WhenAMultilevelSensorReports_ThenTheValueAndUnitAreRead()
    {
        // Act
        var celsius = Decode<SensorMultilevelReport>(0x31, 0x05, 0x01, 0x22, 0x00, 0xE6);
        var fahrenheit = Decode<SensorMultilevelReport>(0x31, 0x05, 0x01, 0x2A, 0x02, 0xD5);

        // Assert
        Assert.Equal(23.0m, celsius.Value);
        Assert.Equal("°C", celsius.ScaleDefinition!.Unit);
        Assert.Equal(72.5m, fahrenheit.Value);
        Assert.Equal("°F", fahrenheit.ScaleDefinition!.Unit);
    }

    [Fact]
    public void WhenAMeterReports_ThenTheValuePreviousValueAndScaleAreRead()
    {
        // Act
        var report = Decode<MeterReport>(0x32, 0x02, 0x21, 0x34, 0x00, 0x00, 0x03, 0xE8, 0x00, 0x3C, 0x00, 0x00, 0x03, 0x84, 0x00);

        // Assert
        Assert.Equal(100.0m, report.Value);
        Assert.Equal(90.0m, report.PreviousValue);
        Assert.Equal(2, report.Scale);
        Assert.Equal("W", report.ScaleDefinition!.Unit);
    }

    [Fact]
    public void WhenAMeterScaleIsSeven_ThenScale2ExtendsIt()
    {
        // Act
        var report = Decode<MeterReport>(0x32, 0x02, 0xA1, 0x19, 0x05, 0x00, 0x00, 0x01);

        // Assert
        Assert.Equal(8, report.Scale);
        Assert.Equal("kVarh", report.ScaleDefinition!.Unit);
        Assert.Equal(5m, report.Value);
    }

    [Fact]
    public void WhenCreatingAThermostatSetpoint_ThenTheValueIsEncodedWithItsPrecision()
    {
        // Act
        var set = ThermostatSetpointSet.Create(ThermostatSetpointSetpointType.Heating1, 21.5m, scale: 0);
        var payload = set.Encode(1)[2..];
        var report = Decode<ThermostatSetpointReport>([0x43, 0x03, .. payload]);

        // Assert
        Assert.Equal(new byte[] { 0x43, 0x01, 0x01, 0x22, 0x00, 0xD7 }, set.Encode(1));
        Assert.Equal(21.5m, report.SetpointValue);
    }

    [Fact]
    public void WhenAThermostatSetpointNeedsALowerPrecision_ThenTheOriginalValueIsRoundedOnce()
    {
        // Act
        var set = ThermostatSetpointSet.Create(ThermostatSetpointSetpointType.Heating1, 1059.6736344614578m, scale: 1);

        // Assert
        Assert.Equal(new byte[] { 0x43, 0x01, 0x01, 0xCC, 0x3F, 0x29, 0x56, 0x22 }, set.Encode(1));
    }

    [Theory]
    [InlineData(0x55, (byte)85, false)]
    [InlineData(0xFF, null, true)]
    public void WhenABatteryReports_ThenTheLevelOrTheLowWarningIsRead(byte level, byte? expectedLevel, bool expectedLow)
    {
        // Act
        var report = Decode<BatteryReport>(0x80, 0x03, level);

        // Assert
        Assert.Equal(expectedLevel, report.Level);
        Assert.Equal(expectedLow, report.IsLow);
    }

    [Theory]
    [InlineData(0x00, false)]
    [InlineData(0xFF, true)]
    [InlineData(0xFE, null)]
    public void WhenABinarySwitchReports_ThenItsStateIsRead(byte value, bool? expected)
    {
        // Act
        var report = Decode<SwitchBinaryReport>(0x25, 0x03, value);

        // Assert
        Assert.Equal(expected, report.IsOn);
    }

    [Theory]
    [InlineData(0x00, (byte)0)]
    [InlineData(0x63, (byte)99)]
    [InlineData(0xFF, (byte)99)]
    [InlineData(0xFE, null)]
    public void WhenAMultilevelSwitchReports_ThenItsLevelIsRead(byte value, byte? expected)
    {
        // Act
        var multilevel = Decode<SwitchMultilevelReport>(0x26, 0x03, value);
        var basic = Decode<BasicReport>(0x20, 0x03, value);

        // Assert
        Assert.Equal(expected, multilevel.CurrentLevel);
        Assert.Equal(expected, basic.CurrentLevel);
    }

    [Theory]
    [InlineData(0x00, false)]
    [InlineData(0xFF, true)]
    public void WhenABinarySensorReports_ThenDetectionIsRead(byte value, bool expected)
    {
        // Act
        var report = Decode<SensorBinaryReport>(0x30, 0x03, value);

        // Assert
        Assert.Equal(expected, report.IsDetected);
    }

    [Fact]
    public void WhenACentralSceneKeyIsPressedTwice_ThenThePressCountIsTwo()
    {
        // Act
        var notification = Decode<CentralSceneNotification>(0x5B, 0x03, 0x07, 0x03, 0x01);

        // Assert
        Assert.Equal(2, notification.PressCount);
        Assert.Equal((byte)1, notification.SceneNumber);
    }

    [Fact]
    public void WhenCentralSceneScenesShareTheirKeyAttributes_ThenEverySceneGetsThem()
    {
        // Act
        var identical = Decode<CentralSceneSupportedReport>(0x5B, 0x02, 0x03, 0x03, 0x0F);
        var perScene = Decode<CentralSceneSupportedReport>(0x5B, 0x02, 0x02, 0x02, 0x01, 0x09);

        // Assert
        Assert.Equal((byte)3, identical.SupportedScenes);
        Assert.Equal<CentralSceneKeyAttributes>(
            [CentralSceneKeyAttributes.KeyPressed1Time, CentralSceneKeyAttributes.KeyReleased, CentralSceneKeyAttributes.KeyHeldDown, CentralSceneKeyAttributes.KeyPressed2Times],
            identical.GetSupportedKeyAttributes(3));
        Assert.Equal<CentralSceneKeyAttributes>([CentralSceneKeyAttributes.KeyPressed1Time], perScene.GetSupportedKeyAttributes(1));
        Assert.Equal<CentralSceneKeyAttributes>([CentralSceneKeyAttributes.KeyPressed1Time, CentralSceneKeyAttributes.KeyPressed2Times], perScene.GetSupportedKeyAttributes(2));
        Assert.Empty(perScene.GetSupportedKeyAttributes(3));
    }

    [Fact]
    public void WhenADoorOpens_ThenTheStateAndVariableAreFound()
    {
        // Act
        var report = Decode<NotificationReport>(0x71, 0x05, 0x00, 0x00, 0x00, 0xFF, 0x06, 0x16, 0x00);

        // Assert
        Assert.False(report.IsIdle);
        Assert.Equal("Door state", report.Variable!.Name);
        Assert.Equal("Window/door is open", report.State!.Label);
    }

    [Fact]
    public void WhenANotificationBecomesIdle_ThenTheVariableNamedByTheParameterIsFound()
    {
        // Act
        var report = Decode<NotificationReport>(0x71, 0x05, 0x00, 0x00, 0x00, 0xFF, 0x05, 0x00, 0x01, 0x02);

        // Assert
        Assert.True(report.IsIdle);
        Assert.Equal("Sensor status", report.Variable!.Name);
        Assert.Null(report.State);
    }

    [Theory]
    [InlineData((byte)0xFE, (byte)0x16)]
    [InlineData((byte)0xFF, (byte)0xFE)]
    public void WhenAReportSaysNoNotificationIsPending_ThenTheTypeIsIdleWithoutAState(byte status, byte notificationEvent)
    {
        // Act
        var report = Decode<NotificationReport>(0x71, 0x05, 0x00, 0x00, 0x00, status, 0x06, notificationEvent, 0x01, 0x16);

        // Assert
        Assert.True(report.IsIdle);
        Assert.Null(report.Variable);
        Assert.Null(report.State);
        Assert.Null(report.EventDefinition);
        Assert.Equal("Access Control", report.TypeDefinition!.Name);
    }

    [Fact]
    public void WhenAVersion1AlarmReports_ThenNoNotificationTypeIsKnown()
    {
        // Act
        var report = Decode<NotificationReport>(0x71, 0x05, 0x15, 0x01);

        // Assert
        Assert.Equal((byte)0x15, report.V1AlarmType);
        Assert.Null(report.TypeDefinition);
        Assert.Null(report.State);
        Assert.False(report.IsIdle);
    }

    [Theory]
    [InlineData(new byte[] { 0x05, 0x01, 0xFF }, -1)]
    [InlineData(new byte[] { 0x05, 0x02, 0x01, 0x00 }, 256)]
    [InlineData(new byte[] { 0x05, 0x04, 0x00, 0x01, 0x00, 0x00 }, 65536)]
    public void WhenAConfigurationParameterReports_ThenItsSignedValueIsRead(byte[] payload, int expected)
    {
        // Act
        var report = Decode<ConfigurationReport>([0x70, 0x06, .. payload]);

        // Assert
        Assert.Equal(expected, report.Value);
    }

    [Fact]
    public void WhenCreatingAConfigurationSet_ThenTheValueFitsTheSize()
    {
        // Act
        var bytes = ConfigurationSet.Create(5, -1, 2).Encode(1);

        // Assert
        Assert.Equal(new byte[] { 0x70, 0x04, 0x05, 0x02, 0xFF, 0xFF }, bytes);
        Assert.Throws<ArgumentOutOfRangeException>(() => ConfigurationSet.Create(5, 300, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => ConfigurationSet.Create(5, 1, 3));
    }

    [Fact]
    public void WhenSupportedReportsListBits_ThenTheValuesStartAtTheRightOffset()
    {
        // Act
        var sensors = Decode<SensorMultilevelSupportedSensorReport>(0x31, 0x02, 0x11);
        var notifications = Decode<NotificationSupportedReport>(0x71, 0x08, 0x01, 0x62);
        var meter = Decode<MeterSupportedReport>(0x32, 0x04, 0x01, 0x85, 0x01, 0x03);

        // Assert
        Assert.Equal<SensorMultilevelSensorType>([SensorMultilevelSensorType.Temperature, SensorMultilevelSensorType.RelativeHumidity], sensors.GetSupportedSensorTypes());
        Assert.Equal<NotificationType>([NotificationType.Smoke, NotificationType.Water, NotificationType.AccessControl], notifications.GetSupportedNotificationTypes());
        Assert.Equal<int>([0, 2, 7, 8], meter.GetSupportedScales());
    }

    [Fact]
    public void WhenParsingACommandClassList_ThenTheMarkSplitsSupportedFromControlled()
    {
        // Act
        var list = ZWaveCommandClassList.Parse([0x5E, 0x25, 0xF1, 0x00, 0x86, 0xEF, 0x20]);

        // Assert
        Assert.Equal<ZWaveCommandClassId>([(ZWaveCommandClassId)0x5E, ZWaveCommandClassId.SwitchBinary, ZWaveCommandClassId.Version], list.Supported);
        Assert.Equal<ZWaveCommandClassId>([ZWaveCommandClassId.Basic], list.Controlled);
    }

    [Fact]
    public void WhenAnyCommandIsDecoded_ThenNoMemberThrows()
    {
        // Arrange
        var random = new Random(20261128);
        var frames = new List<byte[]>();
        foreach (var sample in ZWaveCommandSamples.All)
        {
            for (var length = 0; length <= sample.Payload.Length; length++)
            {
                frames.Add([sample.CommandClass, sample.Command, .. sample.Payload.AsSpan(0, length)]);
            }

            for (var index = 0; index < 50; index++)
            {
                var frame = new byte[2 + random.Next(24)];
                random.NextBytes(frame);
                frame[0] = sample.CommandClass;
                frame[1] = sample.Command;
                frames.Add(frame);
            }
        }

        var failures = new List<string>();

        // Act
        foreach (var frame in frames)
        {
            var command = ZWaveCommandDecoder.Decode(frame);
            if (ReadEveryMember(command) is { } failure)
            {
                failures.Add($"{Convert.ToHexString(frame)} ({command.GetType().Name}): {failure}");
            }
        }

        // Assert
        Assert.True(failures.Count == 0, $"{failures.Count} frames failed:\n{string.Join("\n", failures.Take(20))}");
    }

    private static string? ReadEveryMember(IZWaveCommand command)
    {
        var type = command.GetType();
        try
        {
            foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                _ = property.GetValue(command);
            }

            foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            {
                var parameters = method.GetParameters();
                if (method.Name.StartsWith("GetSupported", StringComparison.Ordinal) && parameters.Length == 0)
                {
                    _ = method.Invoke(command, null);
                }
            }

            if (command is CentralSceneSupportedReport report)
            {
                for (var scene = -1; scene <= 256; scene++)
                {
                    _ = report.GetSupportedKeyAttributes(scene);
                }
            }

            return null;
        }
        catch (Exception exception)
        {
            var inner = exception is TargetInvocationException { InnerException: { } innerException } ? innerException : exception;
            return $"{inner.GetType().Name}: {inner.Message}";
        }
    }

    private static T Decode<T>(params byte[] frame) where T : class, IZWaveCommand
        => Assert.IsType<T>(ZWaveCommandDecoder.Decode(frame));
}
