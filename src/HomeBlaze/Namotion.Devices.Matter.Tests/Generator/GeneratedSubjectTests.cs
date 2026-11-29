using System.Reflection;
using HomeBlaze.Abstractions.Attributes;
using Namotion.Devices.Matter.Clusters;
using Namotion.Devices.Matter.Generator;

namespace Namotion.Devices.Matter.Tests.Generator;

public class GeneratedSubjectTests
{
    [Fact]
    public void WhenRegenerating_ThenCheckedInFilesAreUpToDate()
    {
        // Arrange
        var directory = Path.Combine(SourceTree.Root, "HomeBlaze", "Namotion.Devices.Matter", "Clusters");

        // Act
        var expected = MatterSubjectGenerator.Generate();
        var actual = Directory.GetFiles(directory, "*.g.cs").ToDictionary(path => Path.GetFileName(path), path => Normalize(File.ReadAllText(path)));

        // Assert
        Assert.True(expected.Keys.Order().SequenceEqual(actual.Keys.Order()), $"The generated file set is out of date. Run: {MatterSubjectGenerator.RegenerateCommand}");
        foreach (var (fileName, content) in expected)
        {
            Assert.True(Normalize(content) == actual[fileName], $"{fileName} is out of date. Run: {MatterSubjectGenerator.RegenerateCommand}");
        }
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

    private static string Normalize(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal);
}
