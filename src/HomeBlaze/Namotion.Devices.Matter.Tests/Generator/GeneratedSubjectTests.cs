using System.Reflection;
using HomeBlaze.Abstractions.Attributes;
using Namotion.Devices.Matter.Clusters;
using Namotion.Devices.Matter.Generator;
using Namotion.Devices.Matter.Generator.States;
using Namotion.Matter.Generator;

namespace Namotion.Devices.Matter.Tests.Generator;

public class GeneratedSubjectTests
{
    [Fact]
    public void WhenRegenerating_ThenCheckedInFilesAreUpToDate()
    {
        // Arrange
        var directory = Path.Combine(GeneratedFiles.SourceDirectory, "HomeBlaze", "Namotion.Devices.Matter", "Clusters");

        // Act
        var outdated = GeneratedFiles.FindOutdated(directory, MatterSubjectGenerator.Generate());

        // Assert
        Assert.True(outdated.Count == 0, $"Out of date: {string.Join(", ", outdated)}. Run: {MatterSubjectGenerator.RegenerateCommand}");
    }

    [Fact]
    public Task WhenSubjectsAreGenerated_ThenEveryOperationAndItsConfirmationMatchTheSnapshot()
    {
        // Act
        var operations = typeof(MatterCluster).Assembly.GetTypes()
            .Where(type => type.Namespace == SubjectCodeWriter.Namespace)
            .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .Select(method => (Type: type, Method: method, Attribute: method.GetCustomAttribute<OperationAttribute>())))
            .Where(entry => entry.Attribute is not null)
            .Select(entry => $"{entry.Type.Name}.{entry.Method.Name}: {entry.Attribute!.Title}, Purpose = {entry.Attribute.Purpose}" +
                             $"{(entry.Attribute.RequiresConfirmation ? ", RequiresConfirmation" : "")}{(entry.Attribute.RequiresUserInterface ? ", RequiresUserInterface" : "")}")
            .Order(StringComparer.Ordinal);

        // Assert
        return Verify(string.Join('\n', operations));
    }

    [Theory]
    [InlineData("DoorLock.LockDoor", "[Operation(Title = \"Lock door\")]", "[Operation(Title = \"Unlock door\", RequiresConfirmation = true)]")]
    [InlineData("DoorLock.UnlockDoor", "[Operation(Title = \"Lock door\", RequiresConfirmation = true)]", "[Operation(Title = \"Unlock door\")]")]
    public void WhenCommandIsTimed_ThenItsOperationRequiresConfirmationUnlessExempt(string exemption, string lockOperation, string unlockOperation)
    {
        // Arrange
        var operations = new OperationLists { UnconfirmedTimedCommands = [exemption] };

        // Act
        var file = SubjectCodeWriter.Generate(DataModelLoader.LoadBuiltIn(), operations, StateLists.LoadBuiltIn())["DoorLockCluster.g.cs"];

        // Assert
        Assert.Contains(lockOperation, file, StringComparison.Ordinal);
        Assert.Contains(unlockOperation, file, StringComparison.Ordinal);
    }

    [Fact]
    public void WhenTimedCommandIsNotExempt_ThenItsOperationStaysConfirmed()
    {
        // Arrange
        var operations = new OperationLists();

        // Act
        var file = SubjectCodeWriter.Generate(DataModelLoader.LoadBuiltIn(), operations, StateLists.LoadBuiltIn())["DoorLockCluster.g.cs"];

        // Assert
        Assert.Contains("[Operation(Title = \"Lock door\", RequiresConfirmation = true)]", file, StringComparison.Ordinal);
        Assert.Contains("[Operation(Title = \"Unlock door\", RequiresConfirmation = true)]", file, StringComparison.Ordinal);
    }

    [Fact]
    public void WhenFieldIsListedAsNullSentAsNull_ThenItsNullIsSentWhileOtherOptionalNullsAreLeftOut()
    {
        // Arrange
        var operations = new OperationLists
        {
            NullSentAsNull = ["WebRtcTransportProvider.SolicitOffer.VideoStreamId", "WebRtcTransportProvider.ProvideOffer.VideoStreamId"]
        };

        // Act
        var file = SubjectCodeWriter.Generate(DataModelLoader.LoadBuiltIn(), operations, StateLists.LoadBuiltIn())["WebRtcTransportProviderCluster.g.cs"];

        // Assert
        Assert.Contains("VideoStreamId = ToUInt16(videoStreamId, nameof(videoStreamId))", file, StringComparison.Ordinal);
        Assert.Contains("AudioStreamId = audioStreamId is null ? Optional<ushort?>.Absent", file, StringComparison.Ordinal);
        Assert.DoesNotContain("VideoStreamId = videoStreamId is null", file, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("WebRtcTransportProvider.SolicitOffer.NoSuchField")]
    [InlineData("ValveConfigurationAndControl.Open.TargetLevel")]
    [InlineData("MediaPlayback.ActivateAudioTrack.AudioOutputIndex")]
    public void WhenNullSentAsNullNamesNoOptionalNullableField_ThenGenerationFails(string entry)
    {
        // Arrange
        var operations = new OperationLists { NullSentAsNull = [entry] };

        // Act & Assert
        var exception = Assert.Throws<InvalidDataException>(() => SubjectCodeWriter.Generate(DataModelLoader.LoadBuiltIn(), operations, StateLists.LoadBuiltIn()));
        Assert.Contains(entry, exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void WhenOptionalNullableFieldsAreGenerated_ThenNullsAreLeftOutOrSentAndTheRequestOverloadExists()
    {
        // Act
        var files = SubjectCodeWriter.Generate(DataModelLoader.LoadBuiltIn(), OperationLists.LoadBuiltIn(), StateLists.LoadBuiltIn());

        // Assert
        var valve = files["ValveConfigurationAndControlCluster.g.cs"];
        Assert.Contains("OpenDuration = openDuration is null ? Optional<TimeSpan?>.Absent : openDuration", valve, StringComparison.Ordinal);
        Assert.Contains("public Task OpenAsync(Definition.OpenRequest request, CancellationToken cancellationToken = default)", valve, StringComparison.Ordinal);
        var mediaPlayback = files["MediaPlaybackCluster.g.cs"];
        Assert.Contains("AudioOutputIndex = ToUInt8(audioOutputIndex, nameof(audioOutputIndex))", mediaPlayback, StringComparison.Ordinal);
        Assert.Contains("A null <paramref name=\"audioOutputIndex\"/> is sent as null", mediaPlayback, StringComparison.Ordinal);
        Assert.Contains("A null <paramref name=\"videoStreamId\"/> or <paramref name=\"audioStreamId\"/> is sent as null", files["WebRtcTransportProviderCluster.g.cs"], StringComparison.Ordinal);
    }

    [Fact]
    public void WhenCommandTakesTimesAndDurations_ThenTheyAreParametersCheckedWithTheirNames()
    {
        // Act
        var files = SubjectCodeWriter.Generate(DataModelLoader.LoadBuiltIn(), OperationLists.LoadBuiltIn(), StateLists.LoadBuiltIn());

        // Assert
        var channel = files["ChannelCluster.g.cs"];
        Assert.Contains("GetProgramGuideAsync(DateTimeOffset startTime, DateTimeOffset endTime,", channel, StringComparison.Ordinal);
        Assert.Contains("_ = MatterTime.ToEpochSeconds(startTime, nameof(startTime));", channel, StringComparison.Ordinal);
        Assert.Contains("public Task GroupcastTestingAsync(Definition.GroupcastTestingEnum testOperation, TimeSpan? duration,", files["GroupcastCluster.g.cs"], StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("ValveConfigurationAndControl.Open")]
    [InlineData("DoorLock.SetUser")]
    [InlineData("DoorLock.NoSuchCommand")]
    public void WhenUnconfirmedTimedCommandIsNoTimedOperation_ThenGenerationFails(string entry)
    {
        // Arrange
        var operations = new OperationLists { Denied = ["DoorLock.SetUser"], UnconfirmedTimedCommands = [entry] };

        // Act & Assert
        var exception = Assert.Throws<InvalidDataException>(() => SubjectCodeWriter.Generate(DataModelLoader.LoadBuiltIn(), operations, StateLists.LoadBuiltIn()));
        Assert.Contains(entry, exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void WhenConfirmedCommandIsTimed_ThenGenerationFails()
    {
        // Arrange
        var operations = new OperationLists { ConfirmedCommands = ["DoorLock.UnlockDoor"] };

        // Act & Assert
        var exception = Assert.Throws<InvalidDataException>(() => SubjectCodeWriter.Generate(DataModelLoader.LoadBuiltIn(), operations, StateLists.LoadBuiltIn()));
        Assert.Contains("DoorLock.UnlockDoor", exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("OnOff.OnWithTimedOff.OnTime")]
    [InlineData("OnOff.OnWithTimedOff.NoSuchField")]
    [InlineData("OnOff.NoSuchCommand.OnOffControl")]
    [InlineData("OnOff.OnWithTimedOff")]
    [InlineData("NoSuchField")]
    [InlineData("TransitionTime")]
    public void WhenOptionalBitmapNamesNoBitmapField_ThenGenerationFails(string entry)
    {
        // Arrange
        var operations = new OperationLists { OptionalBitmaps = [entry] };

        // Act & Assert
        var exception = Assert.Throws<InvalidDataException>(() => SubjectCodeWriter.Generate(DataModelLoader.LoadBuiltIn(), operations, StateLists.LoadBuiltIn()));
        Assert.Contains(entry, exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void WhenOptionalBitmapIsABareFieldName_ThenEveryCommandFieldWithThatNameMayBeLeftEmpty()
    {
        // Arrange
        var operations = new OperationLists { OptionalBitmaps = ["OptionsMask"] };

        // Act
        var files = SubjectCodeWriter.Generate(DataModelLoader.LoadBuiltIn(), operations, StateLists.LoadBuiltIn());

        // Assert
        Assert.Contains("Definition.OptionsBitmap? optionsMask, Definition.OptionsBitmap optionsOverride", files["LevelControlCluster.g.cs"], StringComparison.Ordinal);
        Assert.Contains("Definition.OptionsBitmap? optionsMask, Definition.OptionsBitmap optionsOverride", files["ColorControlCluster.g.cs"], StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(typeof(BooleanStateConfigurationCluster), nameof(BooleanStateConfigurationCluster.EnableDisableAlarmAsync))]
    [InlineData(typeof(TemperatureAlarmCluster), nameof(TemperatureAlarmCluster.ModifyEnabledAlarmsAsync))]
    public void WhenCommandTakesAMandatoryBitmap_ThenItsParameterIsRequired(Type clusterType, string methodName)
    {
        // Act
        var parameter = clusterType.GetMethod(methodName)!.GetParameters()[0];

        // Assert
        Assert.True(parameter.ParameterType.IsEnum);
        Assert.False(parameter.HasDefaultValue);
    }

    [Theory]
    [InlineData(typeof(OnOffCluster), nameof(OnOffCluster.OnAsync), true, false)]
    [InlineData(typeof(LevelControlCluster), nameof(LevelControlCluster.MoveToLevelWithOnOffAsync), true, false)]
    [InlineData(typeof(DoorLockCluster), nameof(DoorLockCluster.UnlockDoorAsync), true, true)]
    [InlineData(typeof(DoorLockCluster), nameof(DoorLockCluster.LockDoorAsync), true, false)]
    [InlineData(typeof(ValveConfigurationAndControlCluster), nameof(ValveConfigurationAndControlCluster.OpenAsync), true, true)]
    [InlineData(typeof(DoorLockCluster), nameof(DoorLockCluster.SetUserAsync), false, false)]
    [InlineData(typeof(ClosureControlCluster), nameof(ClosureControlCluster.MoveToAsync), true, true)]
    [InlineData(typeof(ClosureControlCluster), nameof(ClosureControlCluster.StopAsync), true, false)]
    [InlineData(typeof(OperationalCredentialsCluster), nameof(OperationalCredentialsCluster.RemoveFabricAsync), false, false)]
    [InlineData(typeof(BasicInformationCluster), nameof(BasicInformationCluster.SetNodeLabelAsync), false, false)]
    public void WhenCommandIsGenerated_ThenOperationFollowsTheDenyAndConfirmLists(Type clusterType, string methodName, bool isOperation, bool requiresConfirmation)
    {
        // Act
        var attributes = clusterType.GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .Where(method => method.Name == methodName)
            .Select(method => method.GetCustomAttribute<OperationAttribute>())
            .OfType<OperationAttribute>()
            .ToArray();

        // Assert
        Assert.Equal(isOperation, attributes.Length == 1);
        Assert.Equal(requiresConfirmation, attributes.Any(attribute => attribute.RequiresConfirmation));
    }

    [Theory]
    [InlineData("Off", "Off")]
    [InlineData("OffWithEffect", "Off with effect")]
    [InlineData("MoveToLevelWithOnOff", "Move to level with on/off")]
    [InlineData("SetUTCTime", "Set UTC time")]
    [InlineData("OnOff", "On/off")]
    [InlineData("GeneralCommissioning", "General commissioning")]
    [InlineData("WiFiNetworkDiagnostics", "Wi-Fi network diagnostics")]
    [InlineData("SmokeCoAlarm", "Smoke CO alarm")]
    [InlineData("IcdManagement", "ICD management")]
    [InlineData("Pm25ConcentrationMeasurement", "PM2.5 concentration measurement")]
    [InlineData("EnergyEvseMode", "Energy EVSE mode")]
    [InlineData("UpdatePin", "Update PIN")]
    [InlineData("WakeOnLan", "Wake on LAN")]
    public void WhenClusterOrOperationIsGenerated_ThenItsTitleIsTheHumanizedSpecificationName(string specificationName, string expected)
    {
        // Act
        var title = SubjectCodeWriter.GetTitle(specificationName);

        // Assert
        Assert.Equal(expected, title);
    }
}
