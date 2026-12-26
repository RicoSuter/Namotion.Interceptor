using System.Globalization;
using System.Reflection;
using HomeBlaze.Abstractions.Attributes;
using Namotion.Devices.Matter.Generator;
using Namotion.Devices.Matter.Generator.States;
using Namotion.Matter.Generator;
using Namotion.Matter.Generator.Model;

namespace Namotion.Devices.Matter.Tests.Generator;

public class GeneratedStateTests
{
    private static readonly Dictionary<Type, string> TypeNames = new()
    {
        [typeof(decimal)] = "decimal", [typeof(byte)] = "byte", [typeof(sbyte)] = "sbyte", [typeof(short)] = "short", [typeof(ushort)] = "ushort",
        [typeof(int)] = "int", [typeof(uint)] = "uint", [typeof(long)] = "long"
    };

    private static ClusterDefinition[] LoadClusters() => DataModelLoader.LoadBuiltIn().Clusters.Where(cluster => cluster.Id is not null).ToArray();

    private static void Generate(StateLists states) => SubjectCodeWriter.Generate(DataModelLoader.LoadBuiltIn(), OperationLists.LoadBuiltIn(), states);

    private static string GetTypeName(Type type)
        => Nullable.GetUnderlyingType(type) is { } underlying ? GetTypeName(underlying) + "?" : TypeNames.GetValueOrDefault(type, type.Name);

    [Fact]
    public Task WhenSubjectsAreGenerated_ThenEveryAttributeAndParameterWithAUnitMatchesTheSnapshot()
    {
        // Arrange
        var clusters = LoadClusters();
        var rules = new StateRules(clusters, StateLists.LoadBuiltIn());
        var assembly = typeof(MatterCluster).Assembly;

        // Act
        var attributes = clusters.SelectMany(cluster => cluster.Attributes
            .Select(attribute => (Cluster: cluster, Attribute: attribute, State: rules.Classify(cluster, attribute)))
            .Where(entry => entry.State is not null)
            .Select(entry =>
            {
                var className = SubjectCodeWriter.GetClassName(entry.Cluster);
                var property = assembly.GetType($"{SubjectCodeWriter.Namespace}.{className}")!.GetProperty(entry.Attribute.Name)!;
                return $"{className}.{property.Name}: {GetTypeName(property.PropertyType)}, {entry.State!.Unit}";
            }));
        var parameters = clusters.SelectMany(cluster => cluster.Commands.Where(command => command.IsRequest).SelectMany(command => command.Fields
            .Select(field => (Field: field, Unit: rules.GetConversion(cluster, command, field)))
            .Where(entry => entry.Unit is not null)
            .Select(entry =>
            {
                var className = SubjectCodeWriter.GetClassName(cluster);
                var parameter = assembly.GetType($"{SubjectCodeWriter.Namespace}.{className}")!.GetMethods()
                    .Where(method => method.Name == command.Name + "Async")
                    .SelectMany(method => method.GetParameters())
                    .Single(candidate => string.Equals(candidate.Name, entry.Field.Name, StringComparison.OrdinalIgnoreCase));
                return $"{className}.{command.Name}Async({parameter.Name}): {GetTypeName(parameter.ParameterType)}, {entry.Unit}";
            })));

        // Assert
        string[] lines = ["Attributes:", .. attributes.Order(StringComparer.Ordinal), "", "Parameters:", .. parameters.Order(StringComparer.Ordinal)];
        return Verify(string.Join('\n', lines));
    }

    [Fact]
    public void WhenAttributeHasAFactorOfOne_ThenItKeepsItsIntegerTypeAndGetsTheUnit()
    {
        // Act
        var property = typeof(Clusters.PressureMeasurementCluster).GetProperty(nameof(Clusters.PressureMeasurementCluster.MeasuredValue))!;

        // Assert
        Assert.Equal(typeof(short?), property.PropertyType);
        Assert.Equal(StateUnit.Hectopascal, property.GetCustomAttribute<StateAttribute>()!.Unit);
    }

    [Theory]
    [InlineData("NoSuchCluster.MeasuredValue")]
    [InlineData("OnOff.NoSuchAttribute")]
    [InlineData("Thermostat.SetpointRaiseLower.NoSuchField")]
    [InlineData("Thermostat.NoSuchCommand.Amount")]
    public void WhenScaleNamesNoAttributeOrField_ThenGenerationFails(string entry)
    {
        // Arrange
        var states = new StateLists { Scales = new Dictionary<string, UnitScale> { [entry] = new() { Unit = StateUnit.Percent } } };

        // Act & Assert
        var exception = Assert.Throws<InvalidDataException>(() => Generate(states));
        Assert.Contains($"'{entry}'", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void WhenScaleIsOnAnAttributeWithASemanticUnit_ThenGenerationFails()
    {
        // Arrange
        var states = new StateLists
        {
            SemanticUnits = new Dictionary<string, UnitScale> { ["temperature"] = new() { Unit = StateUnit.DegreeCelsius, Factor = 0.01m } },
            Scales = new Dictionary<string, UnitScale> { ["TemperatureMeasurement.MeasuredValue"] = new() { Unit = StateUnit.DegreeCelsius, Factor = 0.01m } }
        };

        // Act & Assert
        var exception = Assert.Throws<InvalidDataException>(() => Generate(states));
        Assert.Equal("The scale 'TemperatureMeasurement.MeasuredValue' is of the type 'temperature', which has a semantic unit.", exception.Message);
    }

    [Theory]
    [InlineData("BasicInformation.VendorName")]
    [InlineData("OnOff.OnOff")]
    [InlineData("OnOff.StartUpOnOff")]
    [InlineData("GeneralDiagnostics.UpTime")]
    public void WhenScaleIsOnATypeThatIsNoConvertibleInteger_ThenGenerationFails(string entry)
    {
        // Arrange
        var states = new StateLists { Scales = new Dictionary<string, UnitScale> { [entry] = new() { Unit = StateUnit.Percent } } };

        // Act & Assert
        var exception = Assert.Throws<InvalidDataException>(() => Generate(states));
        Assert.Contains("which is not a signed integer or an unsigned integer of up to 32 bits", exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("0.3")]
    [InlineData("2.5")]
    [InlineData("0")]
    [InlineData("-0.01")]
    public void WhenFactorIsNeitherAnIntegerNorItsInverse_ThenGenerationFails(string factor)
    {
        // Arrange
        var states = new StateLists
        {
            Scales = new Dictionary<string, UnitScale> { ["LevelControl.OnLevel"] = new() { Unit = StateUnit.Percent, Factor = decimal.Parse(factor, CultureInfo.InvariantCulture) } }
        };

        // Act & Assert
        var exception = Assert.Throws<InvalidDataException>(() => Generate(states));
        Assert.Contains("which is neither an integer nor 1 divided by an integer", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void WhenConversionIsUnknown_ThenGenerationFails()
    {
        // Arrange
        var states = new StateLists
        {
            Scales = new Dictionary<string, UnitScale> { ["IlluminanceMeasurement.MeasuredValue"] = new() { Unit = StateUnit.Lux, Conversion = "Log" } }
        };

        // Act & Assert
        var exception = Assert.Throws<InvalidDataException>(() => Generate(states));
        Assert.Equal("The scale 'IlluminanceMeasurement.MeasuredValue' has the unknown conversion 'Log'.", exception.Message);
    }

    [Fact]
    public void WhenConversionHasAFactor_ThenGenerationFails()
    {
        // Arrange
        var states = new StateLists
        {
            Scales = new Dictionary<string, UnitScale> { ["IlluminanceMeasurement.MeasuredValue"] = new() { Unit = StateUnit.Lux, Factor = 0.01m, Conversion = StateRules.LogLux } }
        };

        // Act & Assert
        var exception = Assert.Throws<InvalidDataException>(() => Generate(states));
        Assert.Equal("The scale 'IlluminanceMeasurement.MeasuredValue' has both a factor and a conversion.", exception.Message);
    }

    [Theory]
    [InlineData("LevelControl.OnLevel")]
    [InlineData("LevelControl.MoveToLevel.Level")]
    public void WhenConversionIsOnAWrittenValue_ThenGenerationFails(string entry)
    {
        // Arrange
        var states = new StateLists { Scales = new Dictionary<string, UnitScale> { [entry] = new() { Unit = StateUnit.Lux, Conversion = StateRules.LogLux } } };

        // Act & Assert
        var exception = Assert.Throws<InvalidDataException>(() => Generate(states));
        Assert.Equal($"The scale '{entry}' converts {entry} with LogLux, which applies to attributes that are not writable only.", exception.Message);
    }

    [Theory]
    [InlineData("LevelControl.OnLevel")]
    [InlineData("LevelControl.MoveToLevel.Level")]
    public void WhenIntegerFactorIsOnAWrittenValue_ThenGenerationFails(string entry)
    {
        // Arrange
        var states = new StateLists { Scales = new Dictionary<string, UnitScale> { [entry] = new() { Unit = StateUnit.LiterPerHour, Factor = 100 } } };

        // Act & Assert
        var exception = Assert.Throws<InvalidDataException>(() => Generate(states));
        Assert.Equal($"The scale '{entry}' multiplies {entry} by 100, which applies to attributes that are not writable only.", exception.Message);
    }

    [Fact]
    public void WhenLogLuxIsOnAnotherWireTypeThanUInt16_ThenGenerationFails()
    {
        // Arrange
        var states = new StateLists
        {
            Scales = new Dictionary<string, UnitScale> { ["LevelControl.CurrentLevel"] = new() { Unit = StateUnit.Lux, Conversion = StateRules.LogLux } }
        };

        // Act & Assert
        var exception = Assert.Throws<InvalidDataException>(() => Generate(states));
        Assert.Equal("The scale 'LevelControl.CurrentLevel' converts LevelControl.CurrentLevel with LogLux, which needs the wire type uint16, not 'uint8'.", exception.Message);
    }

    [Fact]
    public void WhenScaleNamesAFieldWithoutParameter_ThenGenerationFails()
    {
        // Arrange
        var states = new StateLists
        {
            Scales = new Dictionary<string, UnitScale> { ["ScenesManagement.AddScene.SceneId"] = new() { Unit = StateUnit.Percent, Factor = 0.01m } }
        };

        // Act & Assert
        var exception = Assert.Throws<InvalidDataException>(() => Generate(states));
        Assert.Equal(
            "The scale 'ScenesManagement.AddScene.SceneId' names a field of a command that has only the method that takes its payload class, which stays in specification units.",
            exception.Message);
    }

    [Fact]
    public void WhenWrittenConvertedValueHasANarrowWireType_ThenGenerationFails()
    {
        // Arrange
        var states = new StateLists
        {
            Scales = new Dictionary<string, UnitScale> { ["PumpConfigurationAndControl.LifetimeRunningHours"] = new() { Unit = StateUnit.Hour, Factor = 0.01m } }
        };

        // Act & Assert
        var exception = Assert.Throws<InvalidDataException>(() => Generate(states));
        Assert.Equal(
            "The scale 'PumpConfigurationAndControl.LifetimeRunningHours' converts PumpConfigurationAndControl.LifetimeRunningHours, which is written and of the type 'uint24', whose range is narrower than its C# type.",
            exception.Message);
    }

    [Fact]
    public void WhenSemanticUnitMatchesNothing_ThenGenerationFails()
    {
        // Arrange
        var states = new StateLists { SemanticUnits = new Dictionary<string, UnitScale> { ["energy-mVAh"] = new() { Unit = StateUnit.VoltAmpereHour, Factor = 0.001m } } };

        // Act & Assert
        var exception = Assert.Throws<InvalidDataException>(() => Generate(states));
        Assert.Equal("The semantic unit 'energy-mVAh' matches no attribute or command field.", exception.Message);
    }
}
