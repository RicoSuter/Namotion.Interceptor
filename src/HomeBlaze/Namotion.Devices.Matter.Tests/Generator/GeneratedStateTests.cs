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

    // The flags of the generated [State], the unit of an attribute without one, and the code of the conversion, which no attribute carries.
    private static string GetFlags(StateAttribute? state, UnitConversion? unit)
    {
        string?[] flags =
        [
            state is null ? "not state" : null,
            state?.IsDiscrete == true ? "discrete" : null,
            state?.IsUnitSet == true ? state.Unit.ToString() : null,
            state is null ? unit?.Unit.ToString() : null,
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
        var units = new UnitRules(clusters, StateLists.LoadBuiltIn());
        var assembly = typeof(MatterCluster).Assembly;

        // Act
        // Every state attribute, and every attribute with a unit that is not state, read from the generated properties.
        var attributes = clusters.SelectMany(cluster => cluster.Attributes
            .Select(attribute =>
            {
                var className = SubjectCodeWriter.GetClassName(cluster);
                var property = assembly.GetType($"{SubjectCodeWriter.Namespace}.{className}")!.GetProperty(attribute.Name)!;
                return (ClassName: className, Property: property, State: property.GetCustomAttribute<StateAttribute>(), Unit: units.GetConversion(cluster, attribute));
            })
            .Where(entry => entry.State is not null || entry.Unit is not null)
            .Select(entry =>
            {
                // Every attribute property is nullable; a reference type carries it as an annotation only.
                var nullable = entry.Property.PropertyType.IsValueType ? "" : "?";
                return $"{entry.ClassName}.{entry.Property.Name}: {GetTypeName(entry.Property.PropertyType)}{nullable}{GetFlags(entry.State, entry.Unit)}";
            }));
        var parameters = clusters.SelectMany(cluster => cluster.Commands.Where(command => command.IsRequest).SelectMany(command => command.Fields
            .Select(field => (Field: field, Unit: units.GetConversion(cluster, command, field)))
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
}
