using System.Reflection;
using HomeBlaze.Abstractions.Attributes;
using Namotion.Devices.Matter.Clusters;
using Namotion.Devices.Matter.Generator;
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
        var exception = Assert.Throws<InvalidDataException>(() => SubjectCodeWriter.Generate(DataModelLoader.LoadBuiltIn(), operations));
        Assert.Contains(entry, exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void WhenOptionalBitmapIsABareFieldName_ThenEveryCommandFieldWithThatNameMayBeLeftEmpty()
    {
        // Arrange
        var operations = new OperationLists { OptionalBitmaps = ["OptionsMask"] };

        // Act
        var files = SubjectCodeWriter.Generate(DataModelLoader.LoadBuiltIn(), operations);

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
