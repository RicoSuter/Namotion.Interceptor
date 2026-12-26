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
        [typeof(int)] = "int", [typeof(uint)] = "uint", [typeof(long)] = "long", [typeof(ulong)] = "ulong", [typeof(float)] = "float",
        [typeof(double)] = "double", [typeof(bool)] = "bool", [typeof(string)] = "string"
    };

    private static ClusterDefinition[] LoadClusters() => DataModelLoader.LoadBuiltIn().Clusters.Where(cluster => cluster.Id is not null).ToArray();

    private static void Generate(StateLists states) => SubjectCodeWriter.Generate(DataModelLoader.LoadBuiltIn(), OperationLists.LoadBuiltIn(), states);

    private static string GetTypeName(Type type)
    {
        if (Nullable.GetUnderlyingType(type) is { } underlying)
        {
            return GetTypeName(underlying) + "?";
        }

        return type.IsGenericType
            ? $"{type.Name[..type.Name.IndexOf('`', StringComparison.Ordinal)]}<{string.Join(", ", type.GetGenericArguments().Select(GetTypeName))}>"
            : TypeNames.GetValueOrDefault(type, type.Name);
    }

    private static StateInfo? Classify(string name)
    {
        var parts = name.Split('.');
        var clusters = LoadClusters();
        var cluster = clusters.Single(candidate => candidate.Name == parts[0]);
        return new StateRules(clusters, StateLists.LoadBuiltIn()).Classify(cluster, cluster.Attributes.Single(attribute => attribute.Name == parts[1]));
    }

    // The flags of the generated [State], and the code of the conversion, which no attribute carries.
    private static string GetFlags(StateAttribute? state, UnitConversion? unit)
    {
        string?[] flags =
        [
            state is null ? "not state" : null,
            state?.IsDiscrete == true ? "discrete" : null,
            state?.IsUnitSet == true ? state.Unit.ToString() : null,
            unit?.Code,
            state is { IsHistorized: false } ? "not historized" : null,
            state?.IsCumulative == true ? "cumulative" : null
        ];
        return string.Concat(flags.OfType<string>().Select(flag => ", " + flag));
    }

    [Fact]
    public Task WhenSubjectsAreGenerated_ThenEveryStateAttributeAndItsFlagsMatchTheSnapshot()
    {
        // Arrange
        var clusters = LoadClusters();
        var rules = new StateRules(clusters, StateLists.LoadBuiltIn());
        var assembly = typeof(MatterCluster).Assembly;

        // Act
        // Every state attribute, and every attribute with a unit that is not state, read from the generated properties.
        var attributes = clusters.SelectMany(cluster => cluster.Attributes
            .Select(attribute =>
            {
                var className = SubjectCodeWriter.GetClassName(cluster);
                var property = assembly.GetType($"{SubjectCodeWriter.Namespace}.{className}")!.GetProperty(attribute.Name)!;
                return (ClassName: className, Property: property, State: property.GetCustomAttribute<StateAttribute>(), Unit: rules.Units.GetConversion(cluster, attribute));
            })
            .Where(entry => entry.State is not null || entry.Unit is not null)
            .Select(entry =>
            {
                // Every attribute property is nullable; a reference type carries it as an annotation only.
                var nullable = entry.Property.PropertyType.IsValueType ? "" : "?";
                return $"{entry.ClassName}.{entry.Property.Name}: {GetTypeName(entry.Property.PropertyType)}{nullable}{GetFlags(entry.State, entry.Unit)}";
            }));
        var parameters = clusters.SelectMany(cluster => cluster.Commands.Where(command => command.IsRequest).SelectMany(command => command.Fields
            .Select(field => (Field: field, Unit: rules.Units.GetConversion(cluster, command, field)))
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

    [Theory]
    [InlineData("DoorLock.AliroReaderVerificationKey")]
    [InlineData("DoorLock.AliroSupportedBleuwbProtocolVersions")]
    [InlineData("Thermostat.ActivePresetHandle")]
    [InlineData("GeneralDiagnostics.UpTime")]
    [InlineData("Descriptor.PartsList")]
    [InlineData("BasicInformation.SoftwareVersionString")]
    [InlineData("BridgedDeviceBasicInformation.Reachable")]
    public void WhenAttributeIsAByteStringOrExcluded_ThenItIsNoState(string name)
    {
        // Act
        var state = Classify(name);

        // Assert
        Assert.Null(state);
    }

    [Theory]
    [InlineData("OnOff.OnOff")]
    [InlineData("OnOff.StartUpOnOff")]
    [InlineData("OccupancySensing.Occupancy")]
    public void WhenAttributeIsABoolAnEnumOrABitmap_ThenItIsDiscreteState(string name)
    {
        // Act
        var state = Classify(name);

        // Assert
        Assert.True(state?.IsDiscrete);
    }

    [Theory]
    [InlineData("LevelControl.CurrentLevel")]
    [InlineData("BasicInformation.Location")]
    [InlineData("PowerSource.ActiveBatFaults")]
    [InlineData("OccupancySensing.HoldTime")]
    public void WhenAttributeIsOfAnotherType_ThenItIsStateThatIsNotDiscrete(string name)
    {
        // Act
        var state = Classify(name);

        // Assert
        Assert.NotNull(state);
        Assert.False(state.IsDiscrete);
        Assert.True(state.IsHistorized);
    }

    [Theory]
    [InlineData("GeneralDiagnostics.RebootCount")]
    [InlineData("ThreadNetworkDiagnostics.RoutingRole")]
    [InlineData("AdministratorCommissioning.WindowStatus")]
    public void WhenAttributeOfAnExcludedClusterIsIncluded_ThenItIsState(string name)
    {
        // Act
        var state = Classify(name);

        // Assert
        Assert.NotNull(state);
    }

    [Fact]
    public void WhenExcludedAttributeHasAUnit_ThenItKeepsItsConversionWithoutState()
    {
        // Act
        var property = typeof(Clusters.WindowCoveringCluster).GetProperty(nameof(Clusters.WindowCoveringCluster.CurrentPositionLiftPercentage))!;

        // Assert
        Assert.Equal(typeof(decimal?), property.PropertyType);
        Assert.Null(property.GetCustomAttribute<StateAttribute>());
    }

    [Fact]
    public void WhenClusterIsGenerated_ThenItsGlobalAttributesAreNoState()
    {
        // Act
        string[] names =
        [
            nameof(MatterCluster.GeneratedCommandList), nameof(MatterCluster.AcceptedCommandList), nameof(MatterCluster.AttributeList),
            nameof(MatterCluster.FeatureMap), nameof(MatterCluster.ClusterRevision)
        ];
        var globals = typeof(MatterCluster).GetProperties().Where(property => names.Contains(property.Name)).ToArray();

        // Assert
        Assert.Equal(5, globals.Length);
        Assert.All(globals, property => Assert.Null(property.GetCustomAttribute<StateAttribute>()));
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
            Scales = new Dictionary<string, UnitScale> { ["IlluminanceMeasurement.MeasuredValue"] = new() { Unit = StateUnit.Lux, Factor = 0.01m, Conversion = UnitRules.LogLux } }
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
        var states = new StateLists { Scales = new Dictionary<string, UnitScale> { [entry] = new() { Unit = StateUnit.Lux, Conversion = UnitRules.LogLux } } };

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
            Scales = new Dictionary<string, UnitScale> { ["LevelControl.CurrentLevel"] = new() { Unit = StateUnit.Lux, Conversion = UnitRules.LogLux } }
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
    public void WhenExcludedClusterDoesNotExist_ThenGenerationFails()
    {
        // Arrange
        var states = new StateLists { ExcludedClusters = ["NoSuchCluster"] };

        // Act & Assert
        var exception = Assert.Throws<InvalidDataException>(() => Generate(states));
        Assert.Equal("The excluded cluster 'NoSuchCluster' does not exist.", exception.Message);
    }

    [Theory]
    [InlineData("includedAttributes")]
    [InlineData("excludedAttributes")]
    [InlineData("notHistorized")]
    [InlineData("cumulative")]
    public void WhenAttributeListNamesNoAttribute_ThenGenerationFails(string listName)
    {
        // Arrange
        string[] entries = ["OnOff.NoSuchAttribute"];
        var states = listName switch
        {
            "includedAttributes" => new StateLists { IncludedAttributes = entries },
            "excludedAttributes" => new StateLists { ExcludedAttributes = entries },
            "notHistorized" => new StateLists { NotHistorized = entries },
            _ => new StateLists { Cumulative = entries }
        };

        // Act & Assert
        var exception = Assert.Throws<InvalidDataException>(() => Generate(states));
        Assert.Equal($"The {listName} entry 'OnOff.NoSuchAttribute' names no attribute.", exception.Message);
    }

    [Fact]
    public void WhenIncludedAttributeIsOfAClusterThatIsNotExcluded_ThenGenerationFails()
    {
        // Arrange
        var states = new StateLists { IncludedAttributes = ["OnOff.OnOff"] };

        // Act & Assert
        var exception = Assert.Throws<InvalidDataException>(() => Generate(states));
        Assert.Equal("The includedAttributes entry 'OnOff.OnOff' is of a cluster that is not excluded.", exception.Message);
    }

    [Fact]
    public void WhenIncludedAttributeIsAByteString_ThenGenerationFails()
    {
        // Arrange
        var states = new StateLists { ExcludedClusters = ["ThreadNetworkDiagnostics"], IncludedAttributes = ["ThreadNetworkDiagnostics.MeshLocalPrefix"] };

        // Act & Assert
        var exception = Assert.Throws<InvalidDataException>(() => Generate(states));
        Assert.Equal("The includedAttributes entry 'ThreadNetworkDiagnostics.MeshLocalPrefix' is a byte string, which is never state.", exception.Message);
    }

    [Theory]
    [InlineData("GeneralDiagnostics.UpTime")]
    [InlineData("DoorLock.AliroReaderVerificationKey")]
    public void WhenExcludedAttributeIsNoStateAnyway_ThenGenerationFails(string entry)
    {
        // Arrange
        var states = new StateLists { ExcludedClusters = ["GeneralDiagnostics"], ExcludedAttributes = [entry] };

        // Act & Assert
        var exception = Assert.Throws<InvalidDataException>(() => Generate(states));
        Assert.Equal($"The excludedAttributes entry '{entry}' is no state even without the entry.", exception.Message);
    }

    [Theory]
    [InlineData("GeneralDiagnostics.UpTime")]
    [InlineData("BasicInformation.VendorName")]
    [InlineData("DoorLock.AliroReaderVerificationKey")]
    public void WhenNotHistorizedAttributeIsNoState_ThenGenerationFails(string entry)
    {
        // Arrange
        var states = new StateLists { ExcludedClusters = ["GeneralDiagnostics"], ExcludedAttributes = ["BasicInformation.VendorName"], NotHistorized = [entry] };

        // Act & Assert
        var exception = Assert.Throws<InvalidDataException>(() => Generate(states));
        Assert.Equal($"The notHistorized entry '{entry}' is no state.", exception.Message);
    }

    [Theory]
    [InlineData("GeneralDiagnostics.UpTime")]
    [InlineData("BasicInformation.ConfigurationVersion")]
    [InlineData("OnOff.OnOff")]
    [InlineData("OnOff.StartUpOnOff")]
    [InlineData("PowerSource.ActiveBatFaults")]
    public void WhenCumulativeAttributeIsNoNumericState_ThenGenerationFails(string entry)
    {
        // Arrange
        var states = new StateLists { ExcludedClusters = ["GeneralDiagnostics"], ExcludedAttributes = ["BasicInformation.ConfigurationVersion"], Cumulative = [entry] };

        // Act & Assert
        var exception = Assert.Throws<InvalidDataException>(() => Generate(states));
        Assert.Equal($"The cumulative entry '{entry}' is not a numeric state attribute.", exception.Message);
    }

    [Fact]
    public void WhenEntryAppearsTwiceInAList_ThenGenerationFails()
    {
        // Arrange
        var states = new StateLists { ExcludedClusters = ["Descriptor", "Descriptor"] };

        // Act & Assert
        var exception = Assert.Throws<InvalidDataException>(() => Generate(states));
        Assert.Equal("The entry 'Descriptor' appears twice in excludedClusters.", exception.Message);
    }

    [Fact]
    public void WhenEntryIsIncludedAndExcluded_ThenGenerationFails()
    {
        // Arrange
        var states = new StateLists
        {
            ExcludedClusters = ["GeneralDiagnostics"], IncludedAttributes = ["GeneralDiagnostics.RebootCount"], ExcludedAttributes = ["GeneralDiagnostics.RebootCount"]
        };

        // Act & Assert
        var exception = Assert.Throws<InvalidDataException>(() => Generate(states));
        Assert.Equal("The entry 'GeneralDiagnostics.RebootCount' appears in both includedAttributes and excludedAttributes.", exception.Message);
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
