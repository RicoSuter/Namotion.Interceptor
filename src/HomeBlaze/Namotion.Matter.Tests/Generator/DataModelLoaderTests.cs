using Namotion.Matter.Generator;
using Namotion.Matter.Generator.Model;
using Namotion.Matter.Generator.Model.Types;

namespace Namotion.Matter.Tests.Generator;

public class DataModelLoaderTests
{
    internal const string TestCluster = """
        {"id": 4660, "name": "Test", "revision": 2,
         "features": [{"bit": 0, "code": "LT", "name": "Lighting", "conformance": "optional"}],
         "attributes": [
           {"id": 0, "name": "Mode", "type": "ModeEnum", "nullable": true, "writable": true, "conformance": "mandatory"},
           {"id": 1, "name": "Targets", "type": "list", "entry": "TargetStruct", "conformance": "mandatory"},
           {"id": 2, "name": "Hidden", "type": "uint8", "conformance": "disallowed"},
           {"id": 3, "name": "Reserved", "conformance": "deprecated"}],
         "commands": [
           {"id": 0, "name": "MoveTo", "direction": "request", "timed": true, "conformance": "mandatory", "fields": [
             {"id": 0, "name": "Level", "type": "uint8", "conformance": "mandatory"},
             {"id": 1, "name": "Options", "type": "OptionsBitmap", "conformance": "optional"},
             {"id": 2, "name": "Steps", "type": "list", "entry": "uint8", "conformance": "mandatory"},
             {"id": 3, "name": "Targets", "type": "list", "entry": "TargetStruct", "conformance": "optional"}]},
           {"id": 1, "name": "Query", "direction": "request", "response": "QueryResponse", "conformance": "mandatory", "fields": []},
           {"id": 2, "name": "QueryResponse", "direction": "response", "conformance": "mandatory", "fields": [
             {"id": 0, "name": "Count", "type": "uint16", "conformance": "mandatory"}]}],
         "events": [
           {"id": 0, "name": "Changed", "priority": "critical", "conformance": "mandatory", "fields": [
             {"id": 0, "name": "Time", "type": "epoch-s", "conformance": "mandatory"},
             {"id": 1, "name": "Mode", "type": "ModeEnum", "conformance": "mandatory"}]}],
         "datatypes": [
           {"name": "ModeEnum", "kind": "enum", "base": "enum8", "items": [
             {"value": 0, "name": "Auto", "conformance": "mandatory"},
             {"value": 1, "name": "Manual", "conformance": "mandatory"}]},
           {"name": "OptionsBitmap", "kind": "bitmap", "base": "map8", "bits": [
             {"from": 0, "to": 0, "name": "Fast", "conformance": "mandatory"},
             {"from": 1, "to": 2, "name": "Speed", "conformance": "mandatory"}]},
           {"name": "TargetStruct", "kind": "struct", "fabricScoped": true, "fields": [
             {"id": 0, "name": "NodeID", "propertyName": "nodeId", "type": "node-id", "conformance": "mandatory"},
             {"id": 1, "name": "Label", "type": "string", "nullable": true, "conformance": "optional"},
             {"id": 254, "name": "FabricIndex", "type": "fabric-idx", "conformance": "mandatory"}]}]}
        """;

    private const string ModeBaseCluster = """
        {"name": "ModeBase", "revision": 2,
         "features": [{"bit": 0, "code": "DEPONOFF", "name": "OnOff", "conformance": "optional"}],
         "attributes": [
           {"id": 0, "name": "SupportedModes", "type": "list", "entry": "ModeOptionStruct", "conformance": "mandatory"},
           {"id": 1, "name": "CurrentMode", "type": "uint8", "conformance": "mandatory"},
           {"id": 3, "name": "OnMode", "type": "uint8", "nullable": true, "conformance": "mandatory", "conditional": true}],
         "commands": [
           {"id": 0, "name": "ChangeToMode", "direction": "request", "conformance": "mandatory", "fields": [
             {"id": 0, "name": "NewMode", "type": "uint8", "conformance": "mandatory"}]}],
         "datatypes": [
           {"name": "ModeOptionStruct", "kind": "struct", "fields": [
             {"id": 0, "name": "Label", "type": "string", "conformance": "mandatory"},
             {"id": 1, "name": "Mode", "type": "uint8", "conformance": "mandatory"}]}]}
        """;

    private const string DishwasherModeCluster = """
        {"id": 89, "name": "DishwasherMode", "revision": 3, "base": "ModeBase",
         "features": [{"bit": 0, "code": "DEPONOFF", "name": "OnOff", "conformance": "disallowed"}],
         "attributes": [
           {"id": 0, "name": "SupportedModes", "type": "list", "entry": "ModeOptionStruct", "conformance": "mandatory"},
           {"id": 3, "name": "OnMode", "type": "uint8", "nullable": true, "conformance": "disallowed"}],
         "datatypes": [
           {"name": "ModeOptionStruct", "kind": "struct", "fields": [
             {"id": 0, "name": "Label", "type": "string", "conformance": "mandatory"},
             {"id": 1, "name": "Mode", "type": "uint8", "conformance": "mandatory"}]},
           {"name": "ModeTag", "kind": "enum", "base": "enum16", "items": [
             {"value": 16384, "name": "Normal", "conformance": "mandatory"},
             {"value": 16385, "name": "Heavy", "conformance": "mandatory"}]}]}
        """;

    private const string OperationalStateCluster = """
        {"id": 96, "name": "OperationalState", "revision": 3,
         "attributes": [{"id": 4, "name": "State", "type": "StateStruct", "conformance": "mandatory"}],
         "events": [
           {"id": 0, "name": "StateChanged", "priority": "info", "conformance": "mandatory", "fields": [
             {"id": 0, "name": "State", "type": "StateStruct", "conformance": "mandatory"}]}],
         "datatypes": [
           {"name": "StateEnum", "kind": "enum", "base": "enum8", "items": [{"value": 0, "name": "Stopped", "conformance": "mandatory"}]},
           {"name": "StateStruct", "kind": "struct", "fields": [
             {"id": 0, "name": "StateID", "propertyName": "stateId", "type": "StateEnum", "conformance": "mandatory"}]}]}
        """;

    private const string RvcOperationalStateCluster = """
        {"id": 97, "name": "RvcOperationalState", "revision": 3, "base": "OperationalState",
         "datatypes": [
           {"name": "StateEnum", "kind": "enum", "base": "enum8", "items": [
             {"value": 0, "name": "Stopped", "conformance": "mandatory"},
             {"value": 64, "name": "Docked", "conformance": "mandatory"}]}]}
        """;

    private const string ConcentrationMeasurementCluster = """
        {"name": "ConcentrationMeasurement", "revision": 3,
         "attributes": [{"id": 8, "name": "MeasurementUnit", "type": "MeasurementUnitEnum", "conformance": "mandatory"}],
         "datatypes": [
           {"name": "MeasurementUnitEnum", "kind": "enum", "base": "enum8", "items": [{"value": 0, "name": "Ppm", "conformance": "mandatory"}]}]}
        """;

    private const string CarbonMonoxideCluster = """{"id": 1036, "name": "CarbonMonoxideConcentrationMeasurement", "revision": 3, "base": "ConcentrationMeasurement"}""";

    private const string CarbonDioxideCluster = """{"id": 1037, "name": "CarbonDioxideConcentrationMeasurement", "revision": 3, "base": "ConcentrationMeasurement"}""";

    [Fact]
    public void WhenLoadingCluster_ThenAttributesAndTypesAreResolved()
    {
        // Act
        var cluster = LoadSingle(TestCluster);

        // Assert
        Assert.Equal("Test", cluster.Name);
        Assert.Equal(0x1234u, cluster.Id);
        Assert.Equal(2, cluster.Revision);
        var feature = Assert.Single(cluster.Features);
        Assert.Equal(("Lighting", "LT", 0), (feature.Name, feature.Code, feature.Bit));

        Assert.Equal(["Mode", "Targets"], cluster.Attributes.Select(attribute => attribute.Name));
        var mode = cluster.Attributes[0];
        Assert.True(mode.IsNullable);
        Assert.True(mode.IsWritable);
        Assert.Equal(TypeReference.ForDeclared(TypeKind.Enum, "ModeEnum", "Test"), mode.Type);
        Assert.Equal(TypeReference.ForDeclared(TypeKind.Struct, "TargetStruct", "Test"), cluster.Attributes[1].Type.EntryType);

        var modeEnum = Assert.IsType<EnumDefinition>(cluster.DataTypes.Single(dataType => dataType.Name == "ModeEnum"));
        Assert.Equal([(0ul, "Auto"), (1ul, "Manual")], modeEnum.Items.Select(item => (item.Value, item.Name)));
        var bitmap = Assert.IsType<BitmapDefinition>(cluster.DataTypes.Single(dataType => dataType.Name == "OptionsBitmap"));
        Assert.Equal([(0, 0), (1, 2)], bitmap.Bitfields.Select(bitfield => (bitfield.FromBit, bitfield.ToBit)));
    }

    [Fact]
    public void WhenStructIsFabricScoped_ThenFabricIndexFieldIsOptional()
    {
        // Act
        var cluster = LoadSingle(TestCluster);

        // Assert
        var target = Assert.IsType<StructDefinition>(cluster.DataTypes.Single(dataType => dataType.Name == "TargetStruct"));
        Assert.Equal(["NodeId", "Label", "FabricIndex"], target.Fields.Select(field => field.Name));
        Assert.Equal(["nodeId", "label", "fabricIndex"], target.Fields.Select(field => field.WireName));
        Assert.Equal([false, true, true], target.Fields.Select(field => field.IsOptional));
        Assert.Equal([false, true, false], target.Fields.Select(field => field.IsNullable));
        Assert.Equal(254u, target.Fields[2].Id);
    }

    [Fact]
    public void WhenLoadingCommandsAndEvents_ThenPayloadRecordsAreCreated()
    {
        // Act
        var cluster = LoadSingle(TestCluster);

        // Assert
        var moveTo = cluster.Commands[0];
        Assert.Equal(("MoveTo", "moveTo", true, true), (moveTo.Name, moveTo.WireName, moveTo.IsRequest, moveTo.IsTimed));
        Assert.Null(moveTo.ResponseName);
        Assert.Equal("MoveToRequest", moveTo.Payload?.Name);

        var query = cluster.Commands[1];
        Assert.Null(query.Payload);
        Assert.Equal("QueryResponse", query.ResponseName);
        Assert.Equal("QueryResponse", cluster.Commands[2].Payload?.Name);

        var changed = Assert.Single(cluster.Events);
        Assert.Equal(("Changed", "critical", "ChangedEvent"), (changed.Name, changed.Priority, changed.Payload?.Name));
        Assert.Equal(PrimitiveType.EpochSeconds, changed.Fields[0].Type.Primitive);

        var records = cluster.DataTypes.OfType<StructDefinition>().Where(structType => structType.Kind != StructKind.Struct);
        Assert.Equal([("MoveToRequest", StructKind.Request), ("QueryResponse", StructKind.Response), ("ChangedEvent", StructKind.Event)],
            records.Select(record => (record.Name, record.Kind)));
    }

    [Fact]
    public void WhenRequestAndResponseShareAnId_ThenBothAreGenerated()
    {
        // Arrange
        const string cluster = """
            {"id": 4, "name": "Groups", "revision": 4, "commands": [
              {"id": 0, "name": "AddGroup", "direction": "request", "response": "AddGroupResponse", "conformance": "mandatory", "fields": [
                {"id": 0, "name": "GroupId", "type": "group-id", "conformance": "mandatory"},
                {"id": 1, "name": "GroupName", "type": "string", "conformance": "mandatory"}]},
              {"id": 0, "name": "AddGroupResponse", "direction": "response", "conformance": "mandatory", "fields": [
                {"id": 0, "name": "Status", "type": "status", "conformance": "mandatory"},
                {"id": 1, "name": "GroupId", "type": "group-id", "conformance": "mandatory"}]}]}
            """;

        // Act
        var groups = LoadSingle(cluster);

        // Assert
        Assert.Equal([("AddGroup", 0u, true, "AddGroupRequest"), ("AddGroupResponse", 0u, false, "AddGroupResponse")],
            groups.Commands.Select(command => (command.Name, command.Id, command.IsRequest, command.Payload?.Name)));
        Assert.Equal("AddGroupResponse", groups.Commands[0].ResponseName);
        Assert.Equal([("AddGroupRequest", StructKind.Request), ("AddGroupResponse", StructKind.Response)],
            groups.DataTypes.OfType<StructDefinition>().Select(record => (record.Name, record.Kind)));
    }

    [Fact]
    public void WhenElementIsDisallowedOrDeprecatedWithoutType_ThenItIsNotGenerated()
    {
        // Act
        var cluster = LoadSingle(TestCluster);

        // Assert
        Assert.DoesNotContain(cluster.Attributes, attribute => attribute.Name is "Hidden" or "Reserved");
    }

    [Fact]
    public void WhenClusterDerivesFromBase_ThenUnchangedTypesAndRecordsOfTheBaseAreReused()
    {
        // Act
        var model = Load([ModeBaseCluster, DishwasherModeCluster]);

        // Assert
        var dishwasher = model.Clusters.Single(cluster => cluster.Name == "DishwasherMode");
        Assert.Equal("ModeBase", dishwasher.BaseName);
        Assert.Empty(dishwasher.Features);
        Assert.Equal(["SupportedModes", "CurrentMode"], dishwasher.Attributes.Select(attribute => attribute.Name));
        Assert.Equal("ModeBase", dishwasher.Attributes[0].Type.EntryType?.Owner);
        Assert.Equal(TypeReference.ForDeclared(TypeKind.Struct, "ChangeToModeRequest", "ModeBase"), Assert.Single(dishwasher.Commands).Payload);
        Assert.Equal(["ModeTag"], dishwasher.DataTypes.Select(dataType => dataType.Name));

        var modeBase = model.Clusters.Single(cluster => cluster.Name == "ModeBase");
        Assert.Null(modeBase.Id);
        Assert.Equal(["ModeOptionStruct", "ChangeToModeRequest"], modeBase.DataTypes.Select(dataType => dataType.Name));
    }

    [Fact]
    public void WhenDerivedClusterRedeclaresEnum_ThenStructsAndRecordsUsingItAreRedeclared()
    {
        // Act
        var model = Load([OperationalStateCluster, RvcOperationalStateCluster]);

        // Assert
        var rvc = model.Clusters.Single(cluster => cluster.Name == "RvcOperationalState");
        Assert.Equal(["StateEnum", "StateStruct", "StateChangedEvent"], rvc.DataTypes.Select(dataType => dataType.Name));
        Assert.Equal("RvcOperationalState", rvc.Attributes.Single().Type.Owner);
        Assert.Equal("RvcOperationalState", rvc.Events.Single().Payload?.Owner);
        var state = Assert.IsType<StructDefinition>(rvc.DataTypes[1]);
        Assert.Equal("RvcOperationalState", state.Fields.Single().Type.Owner);
    }

    [Fact]
    public void WhenClustersDeriveFromBaseWithoutId_ThenEachIdGetsAClassAndTheTypesAreShared()
    {
        // Act
        var model = Load([ConcentrationMeasurementCluster, CarbonMonoxideCluster, CarbonDioxideCluster]);

        // Assert
        Assert.Equal(["CarbonDioxideConcentrationMeasurement", "CarbonMonoxideConcentrationMeasurement", "ConcentrationMeasurement"], model.Clusters.Select(cluster => cluster.Name));
        var carbonMonoxide = model.Clusters[1];
        Assert.Equal(0x040Cu, carbonMonoxide.Id);
        Assert.Empty(carbonMonoxide.DataTypes);
        Assert.Equal("ConcentrationMeasurement", carbonMonoxide.Attributes.Single().Type.Owner);
        Assert.Equal(["MeasurementUnitEnum"], model.Clusters[2].DataTypes.Select(dataType => dataType.Name));
    }

    [Fact]
    public void WhenClusterRestatesGlobalType_ThenGlobalTypeIsUsed()
    {
        // Arrange
        const string globals = """
            {"name": "MeasurementTypeEnum", "kind": "enum", "base": "enum16", "items": [
               {"value": 0, "name": "Unspecified", "conformance": "mandatory"},
               {"value": 1, "name": "Voltage", "conformance": "mandatory"},
               {"value": 2, "name": "Current", "conformance": "mandatory"}]},
            {"name": "UnusedEnum", "kind": "enum", "base": "enum8", "items": [{"value": 0, "name": "None", "conformance": "mandatory"}]}
            """;
        const string globalAttributes = """
            {"id": 65532, "name": "FeatureMap", "type": "map32", "conformance": "mandatory"},
            {"id": 65533, "name": "ClusterRevision", "type": "uint16", "conformance": "mandatory"}
            """;
        const string cluster = """
            {"id": 144, "name": "Power", "revision": 1,
             "attributes": [{"id": 0, "name": "Type", "type": "MeasurementTypeEnum", "conformance": "mandatory"}],
             "datatypes": [
               {"name": "MeasurementTypeEnum", "kind": "enum", "base": "enum16", "items": [
                 {"value": 0, "name": "Unspecified", "conformance": "mandatory"},
                 {"value": 1, "name": "Voltage", "conformance": "mandatory"}]}]}
            """;

        // Act
        var model = DataModelLoader.Load(
            DataModelSource.Parse($$"""{"globalAttributes": [{{globalAttributes}}], "globalTypes": [{{globals}}], "clusters": [{{cluster}}]}"""),
            new GeneratorOverrides());

        // Assert
        var power = Assert.Single(model.Clusters);
        Assert.Empty(power.DataTypes);
        Assert.Equal("Globals", power.Attributes.Single().Type.Owner);
        Assert.Equal(["MeasurementTypeEnum"], model.Globals.DataTypes.Select(dataType => dataType.Name));
        Assert.Equal(["FeatureMap", "ClusterRevision"], model.Globals.Attributes.Select(attribute => attribute.Name));
    }

    [Fact]
    public void WhenCommandTakesAnotherCommandsFields_ThenThatRecordIsReused()
    {
        // Arrange
        const string cluster = """
            {"id": 8, "name": "LevelControl", "revision": 6, "commands": [
              {"id": 0, "name": "MoveToLevel", "direction": "request", "conformance": "mandatory", "fields": [
                {"id": 0, "name": "Level", "type": "uint8", "conformance": "mandatory"}]},
              {"id": 4, "name": "MoveToLevelWithOnOff", "direction": "request", "conformance": "mandatory", "payloadOf": "MoveToLevel"}]}
            """;

        // Act
        var levelControl = Assert.Single(Load([cluster]).Clusters);

        // Assert
        Assert.Equal(levelControl.Commands[0].Payload, levelControl.Commands[1].Payload);
        Assert.Equal(["level"], levelControl.Commands[1].Fields.Select(field => field.WireName));
        Assert.Equal(["MoveToLevelRequest"], levelControl.DataTypes.Select(dataType => dataType.Name));
    }

    [Fact]
    public void WhenIdentifierIsOverridden_ThenOverrideReplacesTheNamingRule()
    {
        // Arrange
        var overrides = new GeneratorOverrides { Identifiers = new Dictionary<string, string> { ["Test.ModeEnum.Auto"] = "Automatic" } };

        // Act
        var cluster = Assert.Single(Load([TestCluster], overrides).Clusters);

        // Assert
        Assert.Equal("Automatic", cluster.DataTypes.OfType<EnumDefinition>().Single().Items[0].Name);
    }

    [Fact]
    public void WhenIdentifierOverrideMatchesNoElement_ThenLoadingThrows()
    {
        // Arrange
        var overrides = new GeneratorOverrides { Identifiers = new Dictionary<string, string> { ["Test.ModeEnum.Missing"] = "Other" } };

        // Act & Assert
        var exception = Assert.Throws<InvalidDataException>(() => Load([TestCluster], overrides));
        Assert.Contains("The identifier override 'Test.ModeEnum.Missing' in overrides.json matches no element", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void WhenFieldAndAttributeAreListedAsLocalTime_ThenTheyGetTheLocalTimePrimitives()
    {
        // Arrange
        var cluster = TestCluster.Replace("{\"id\": 2, \"name\": \"Hidden\", \"type\": \"uint8\", \"conformance\": \"disallowed\"}",
            "{\"id\": 2, \"name\": \"LocalTime\", \"type\": \"epoch-us\", \"nullable\": true, \"conformance\": \"mandatory\"}", StringComparison.Ordinal);
        var overrides = new GeneratorOverrides { LocalTimes = ["Test.Changed.Time", "Test.LocalTime"] };

        // Act
        var test = Assert.Single(Load([cluster], overrides).Clusters);

        // Assert
        Assert.Equal(PrimitiveType.LocalEpochSeconds, test.Events.Single().Fields[0].Type.Primitive);
        Assert.Equal(PrimitiveType.LocalEpochMicroseconds, test.Attributes.Single(attribute => attribute.Name == "LocalTime").Type.Primitive);
        var record = test.DataTypes.OfType<StructDefinition>().Single(structType => structType.Name == "ChangedEvent");
        Assert.Equal(PrimitiveType.LocalEpochSeconds, record.Fields[0].Type.Primitive);
    }

    [Fact]
    public void WhenLocalTimeMatchesNoField_ThenLoadingThrows()
    {
        // Act & Assert
        var exception = Assert.Throws<InvalidDataException>(() => Load([TestCluster], new GeneratorOverrides { LocalTimes = ["Test.Changed.Missing"] }));
        Assert.Contains("The local time 'Test.Changed.Missing' in overrides.json matches no attribute or field", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void WhenLocalTimeIsNotEpochTime_ThenLoadingThrows()
    {
        // Act & Assert
        var exception = Assert.Throws<InvalidDataException>(() => Load([TestCluster], new GeneratorOverrides { LocalTimes = ["Test.MoveTo.Level"] }));
        Assert.Contains("Test.MoveTo.Level is listed as a local time but its type 'uint8'", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void WhenClusterDeclaresDatatypeNameTwice_ThenLoadingThrows()
    {
        // Arrange
        var cluster = TestCluster.Replace("\"datatypes\": [", "\"datatypes\": [{\"name\": \"ModeEnum\", \"kind\": \"alias\", \"base\": \"uint8\"},", StringComparison.Ordinal);

        // Act & Assert
        var exception = Assert.Throws<InvalidDataException>(() => Load([cluster]));
        Assert.Contains("Test: the datatype name 'ModeEnum' occurs more than once", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void WhenTypedefIsDeclaredByTheOwnClusterAndAnother_ThenTheOwnTypedefIsUsed()
    {
        // Act
        var model = Load([TypedefCluster(1, "First", "uint8"), TypedefCluster(2, "Second", "uint16")]);

        // Assert
        Assert.Equal([PrimitiveType.UInt8, PrimitiveType.UInt16], model.Clusters.Select(cluster => cluster.Attributes.Single().Type.Primitive));
    }

    [Fact]
    public void WhenTypedefIsDeclaredOnlyBySeveralOtherClusters_ThenLoadingThrows()
    {
        // Arrange
        const string user = """
            {"id": 3, "name": "User", "revision": 1, "attributes": [{"id": 0, "name": "Value", "type": "LevelType", "conformance": "mandatory"}]}
            """;

        // Act & Assert
        var exception = Assert.Throws<InvalidDataException>(() => Load([TypedefCluster(1, "First", "uint8"), TypedefCluster(2, "Second", "uint16"), user]));
        Assert.Contains("User.Value: the type 'LevelType' is declared by several clusters: First, Second", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void WhenBitmapIsMap64_ThenUnderlyingTypeIsUInt64AlsoWithOnlyLowBits()
    {
        // Arrange
        var cluster = TestCluster.Replace("\"base\": \"map8\"", "\"base\": \"map64\"", StringComparison.Ordinal);

        // Act
        var bitmap = Assert.Single(Load([cluster]).Clusters).DataTypes.OfType<BitmapDefinition>().Single();

        // Assert
        Assert.Equal(PrimitiveType.UInt64, bitmap.Underlying);
    }

    [Fact]
    public void WhenBitIsOutsideTheWidthOfTheBitmap_ThenLoadingThrows()
    {
        // Arrange
        var cluster = TestCluster.Replace("{\"from\": 1, \"to\": 2, \"name\": \"Speed\"", "{\"from\": 1, \"to\": 8, \"name\": \"Speed\"", StringComparison.Ordinal);

        // Act & Assert
        var exception = Assert.Throws<InvalidDataException>(() => Load([cluster]));
        Assert.Contains("Test.OptionsBitmap.Speed: the bits 1 to 8 do not fit the 8 bits of map8", exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)] // inherited
    [InlineData(true)] // restated
    public void WhenDerivedClusterInheritsOrRestatesALocalTimeWithoutItsOwnEntry_ThenLoadingThrows(bool restated)
    {
        // Arrange
        const string time = "{\"id\": 5, \"name\": \"Started\", \"type\": \"epoch-s\", \"conformance\": \"mandatory\"}";
        var baseCluster = OperationalStateCluster.Replace("\"attributes\": [", "\"attributes\": [" + time + ", ", StringComparison.Ordinal);
        var derived = restated
            ? RvcOperationalStateCluster.Replace("\"datatypes\": [", "\"attributes\": [" + time + "], \"datatypes\": [", StringComparison.Ordinal)
            : RvcOperationalStateCluster;
        var overrides = new GeneratorOverrides { LocalTimes = ["OperationalState.Started"] };

        // Act & Assert
        var exception = Assert.Throws<InvalidDataException>(() => Load([baseCluster, derived], overrides));
        Assert.Contains("RvcOperationalState.Started inherits or restates the element of the local time 'OperationalState.Started' in overrides.json", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void WhenDerivedClusterListsItsOwnLocalTimeEntry_ThenBothClustersGetTheLocalTimePrimitive()
    {
        // Arrange
        const string time = "{\"id\": 5, \"name\": \"Started\", \"type\": \"epoch-s\", \"conformance\": \"mandatory\"}";
        var baseCluster = OperationalStateCluster.Replace("\"attributes\": [", "\"attributes\": [" + time + ", ", StringComparison.Ordinal);
        var overrides = new GeneratorOverrides { LocalTimes = ["OperationalState.Started", "RvcOperationalState.Started"] };

        // Act
        var clusters = Load([baseCluster, RvcOperationalStateCluster], overrides).Clusters;

        // Assert
        Assert.All(clusters, cluster => Assert.Equal(PrimitiveType.LocalEpochSeconds, cluster.Attributes.Single(attribute => attribute.Name == "Started").Type.Primitive));
    }

    [Fact]
    public void WhenLocalTimeIsListedTwice_ThenLoadingThrows()
    {
        // Act & Assert
        var exception = Assert.Throws<InvalidDataException>(() => Load([TestCluster], new GeneratorOverrides { LocalTimes = ["Test.Changed.Time", "Test.Changed.Time"] }));
        Assert.Contains("The local time 'Test.Changed.Time' occurs more than once in overrides.json", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void WhenTypeIsOverridden_ThenTheFieldGetsTheOverriddenType()
    {
        // Arrange
        var overrides = new GeneratorOverrides
        {
            Types = new Dictionary<string, TypeOverride>
            {
                ["Test.Changed.Time"] = new() { From = "epoch-s", To = "elapsed-s" },
                ["Test.MoveTo.Level"] = new() { From = "uint8", To = "elapsed-s8" },
                ["Test.Hidden"] = new() { From = "uint8", To = "ModeEnum" }
            }
        };
        var cluster = TestCluster.Replace("\"name\": \"Hidden\", \"type\": \"uint8\", \"conformance\": \"disallowed\"", "\"name\": \"Hidden\", \"type\": \"uint8\", \"conformance\": \"mandatory\"", StringComparison.Ordinal);

        // Act
        var test = Assert.Single(Load([cluster], overrides).Clusters);

        // Assert
        Assert.Equal(PrimitiveType.ElapsedSeconds, test.Events.Single().Fields[0].Type.Primitive);
        Assert.Equal(PrimitiveType.ElapsedSeconds8, test.Commands[0].Fields[0].Type.Primitive);
        Assert.Equal(TypeReference.ForDeclared(TypeKind.Enum, "ModeEnum", "Test"), test.Attributes.Single(attribute => attribute.Name == "Hidden").Type);
    }

    [Fact]
    public void WhenInheritedFieldIsOverriddenToAnEnum_ThenADerivedClusterUsesItsOwnEnum()
    {
        // Arrange
        const string baseCluster = """
            {"id": 96, "name": "OperationalState", "revision": 3,
             "events": [{"id": 1, "name": "OperationCompletion", "priority": "info", "conformance": "mandatory", "fields": [
               {"id": 0, "name": "CompletionErrorCode", "type": "enum8", "conformance": "mandatory"}]}],
             "datatypes": [{"name": "ErrorStateEnum", "kind": "enum", "base": "enum8", "items": [{"value": 0, "name": "NoError", "conformance": "mandatory"}]}]}
            """;
        const string derived = """
            {"id": 97, "name": "RvcOperationalState", "revision": 3, "base": "OperationalState",
             "datatypes": [{"name": "ErrorStateEnum", "kind": "enum", "base": "enum8", "items": [
               {"value": 0, "name": "NoError", "conformance": "mandatory"}, {"value": 64, "name": "FailedToFindChargingDock", "conformance": "mandatory"}]}]}
            """;
        var overrides = new GeneratorOverrides
        {
            Types = new Dictionary<string, TypeOverride> { ["OperationalState.OperationCompletion.CompletionErrorCode"] = new() { From = "enum8", To = "ErrorStateEnum" } }
        };

        // Act
        var model = Load([baseCluster, derived], overrides);

        // Assert
        Assert.Equal(["OperationalState", "RvcOperationalState"],
            model.Clusters.Select(cluster => cluster.Events.Single().Fields.Single().Type.Owner));
    }

    [Fact]
    public void WhenTypeOverrideMatchesNoField_ThenLoadingThrows()
    {
        // Arrange
        var overrides = new GeneratorOverrides { Types = new Dictionary<string, TypeOverride> { ["Test.Changed.Missing"] = new() { From = "uint32", To = "elapsed-s" } } };

        // Act & Assert
        var exception = Assert.Throws<InvalidDataException>(() => Load([TestCluster], overrides));
        Assert.Contains("The type override 'Test.Changed.Missing' in overrides.json matches no attribute or field", exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Test.Changed.Time", "uint32", "elapsed-s", "expects the type 'uint32', but the model declares 'epoch-s'")]
    [InlineData("Test.MoveTo.Level", "uint8", "elapsed-s", "cannot replace 'uint8' with 'elapsed-s'")]
    [InlineData("Test.MoveTo.Level", "uint8", "string", "the type override 'string' in overrides.json is neither a seconds type nor an enum")]
    [InlineData("Test.MoveTo.Level", "uint8", "TargetStruct", "the type override 'TargetStruct' in overrides.json is neither a seconds type nor an enum")]
    public void WhenTypeOverrideDoesNotFitTheDeclaredType_ThenLoadingThrows(string path, string from, string to, string message)
    {
        // Arrange
        var overrides = new GeneratorOverrides { Types = new Dictionary<string, TypeOverride> { [path] = new() { From = from, To = to } } };

        // Act & Assert
        var exception = Assert.Throws<InvalidDataException>(() => Load([TestCluster], overrides));
        Assert.Contains(message, exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void WhenEnumOverrideHasAnotherWidthThanTheField_ThenLoadingThrows()
    {
        // Arrange: ModeEnum is an enum8
        var overrides = new GeneratorOverrides { Types = new Dictionary<string, TypeOverride> { ["Test.QueryResponse.Count"] = new() { From = "uint16", To = "ModeEnum" } } };

        // Act & Assert
        var exception = Assert.Throws<InvalidDataException>(() => Load([TestCluster], overrides));
        Assert.Contains("cannot replace 'uint16' with 'ModeEnum', an enum8", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void WhenEnumOverrideNamesAnEnumOfAnotherCluster_ThenLoadingThrows()
    {
        // Arrange: ModeEnum belongs to Test
        var cluster = OperationalStateCluster.Replace("\"name\": \"State\", \"type\": \"StateStruct\", \"conformance\": \"mandatory\"}]}]", "\"name\": \"State\", \"type\": \"enum8\", \"conformance\": \"mandatory\"}]}]", StringComparison.Ordinal);
        var overrides = new GeneratorOverrides { Types = new Dictionary<string, TypeOverride> { ["OperationalState.StateChanged.State"] = new() { From = "enum8", To = "ModeEnum" } } };

        // Act & Assert
        var exception = Assert.Throws<InvalidDataException>(() => Load([TestCluster, cluster], overrides));
        Assert.Contains("the type override 'ModeEnum' in overrides.json is neither a seconds type nor an enum of OperationalState, its bases or the globals", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void WhenDerivedClusterRestatesAnOverriddenElement_ThenLoadingThrows()
    {
        // Arrange
        const string derived = """
            {"id": 97, "name": "RvcOperationalState", "revision": 3, "base": "OperationalState",
             "attributes": [{"id": 5, "name": "Phase", "type": "uint16", "conformance": "mandatory"}]}
            """;
        var baseCluster = OperationalStateCluster.Replace("\"attributes\": [", "\"attributes\": [{\"id\": 5, \"name\": \"Phase\", \"type\": \"uint16\", \"conformance\": \"mandatory\"}, ", StringComparison.Ordinal);
        var overrides = new GeneratorOverrides { Types = new Dictionary<string, TypeOverride> { ["OperationalState.Phase"] = new() { From = "uint16", To = "elapsed-s16" } } };

        // Act & Assert
        var exception = Assert.Throws<InvalidDataException>(() => Load([baseCluster, derived], overrides));
        Assert.Contains("RvcOperationalState.Phase restates the element of the type override 'OperationalState.Phase' in overrides.json", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void WhenTypeOverrideMatchesACommandAndAnEventField_ThenLoadingThrows()
    {
        // Arrange
        const string cluster = """
            {"id": 101, "name": "Testing", "revision": 1,
             "commands": [{"id": 0, "name": "Run", "direction": "request", "conformance": "mandatory", "fields": [{"id": 0, "name": "Duration", "type": "uint16", "conformance": "mandatory"}]}],
             "events": [{"id": 0, "name": "Run", "priority": "info", "conformance": "mandatory", "fields": [{"id": 0, "name": "Duration", "type": "uint16", "conformance": "mandatory"}]}]}
            """;
        var overrides = new GeneratorOverrides { Types = new Dictionary<string, TypeOverride> { ["Testing.Run.Duration"] = new() { From = "uint16", To = "elapsed-s16" } } };

        // Act & Assert
        var exception = Assert.Throws<InvalidDataException>(() => Load([cluster], overrides));
        Assert.Contains("The type override 'Testing.Run.Duration' in overrides.json matches 2 elements", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void WhenOverridesRepeatAKey_ThenParsingThrows()
    {
        // Arrange
        const string json = """
            {"types": {
              "Test.Changed.Time": { "from": "epoch-s", "to": "elapsed-s" },
              "Test.Changed.Time": { "from": "epoch-s", "to": "elapsed-s" }}}
            """;
        using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(json));

        // Act & Assert
        var exception = Assert.Throws<InvalidDataException>(() => GeneratorOverrides.Parse(stream));
        Assert.Contains("overrides.json is invalid", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void WhenSeveralOtherClustersDeclareTheSameTypeName_ThenLoadingThrows()
    {
        // Arrange
        static string Declaring(int id, string name) => $$"""
            {"id": {{id}}, "name": "{{name}}", "revision": 1,
             "attributes": [{"id": 0, "name": "Value", "type": "LevelEnum", "conformance": "mandatory"}],
             "datatypes": [{"name": "LevelEnum", "kind": "enum", "base": "enum8", "items": [{"value": 0, "name": "Low", "conformance": "mandatory"}]}]}
            """;
        const string user = """
            {"id": 3, "name": "User", "revision": 1, "attributes": [{"id": 0, "name": "Value", "type": "LevelEnum", "conformance": "mandatory"}]}
            """;

        // Act & Assert
        var exception = Assert.Throws<InvalidDataException>(() => Load([Declaring(1, "First"), Declaring(2, "Second"), user]));
        Assert.Contains("User.Value: the type 'LevelEnum' is declared by several clusters: First, Second", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void WhenClusterTypedefHasTheNameOfAGlobalTypedef_ThenTheClusterTypedefIsUsed()
    {
        // Arrange
        const string globals = """{"name": "LevelType", "kind": "alias", "base": "uint16"}""";

        // Act
        var model = DataModelLoader.Load(
            DataModelSource.Parse($$"""{"globalTypes": [{{globals}}], "clusters": [{{TypedefCluster(1, "First", "uint8")}}]}"""),
            new GeneratorOverrides());

        // Assert
        Assert.Equal(PrimitiveType.UInt8, Assert.Single(model.Clusters).Attributes.Single().Type.Primitive);
    }

    [Fact]
    public void WhenTypedefIsDeclaredByExactlyOneOtherCluster_ThenItResolves()
    {
        // Arrange
        const string user = """
            {"id": 3, "name": "User", "revision": 1, "attributes": [{"id": 0, "name": "Value", "type": "LevelType", "conformance": "mandatory"}]}
            """;

        // Act
        var model = Load([TypedefCluster(1, "First", "uint8"), user]);

        // Assert
        Assert.Equal(PrimitiveType.UInt8, model.Clusters.Single(cluster => cluster.Name == "User").Attributes.Single().Type.Primitive);
    }

    [Fact]
    public void WhenDerivedClusterRestatesTheTypedefOfItsBase_ThenTheBaseIsItsOnlyOwner()
    {
        // Arrange: the typedef names an enum, so the resolved type shows which class owns it
        const string baseCluster = """
            {"name": "LevelBase", "revision": 1, "datatypes": [
              {"name": "LevelEnum", "kind": "enum", "base": "enum8", "items": [{"value": 0, "name": "Low", "conformance": "mandatory"}]},
              {"name": "LevelType", "kind": "alias", "base": "LevelEnum"}]}
            """;
        const string derived = """
            {"id": 1, "name": "Derived", "revision": 1, "base": "LevelBase", "datatypes": [{"name": "LevelType", "kind": "alias", "base": "LevelEnum"}]}
            """;
        const string user = """
            {"id": 3, "name": "User", "revision": 1, "attributes": [{"id": 0, "name": "Value", "type": "LevelType", "conformance": "mandatory"}]}
            """;

        // Act
        var model = Load([baseCluster, derived, user]);

        // Assert
        Assert.Equal(TypeReference.ForDeclared(TypeKind.Enum, "LevelEnum", "LevelBase"), model.Clusters.Single(cluster => cluster.Name == "User").Attributes.Single().Type);
    }

    [Fact]
    public void WhenQualifiedTypeIsMissingInItsCluster_ThenLoadingThrows()
    {
        // Arrange
        const string user = """
            {"id": 3, "name": "User", "revision": 1, "attributes": [{"id": 0, "name": "Value", "type": "Test.LevelType", "conformance": "mandatory"}]}
            """;

        // Act & Assert
        var exception = Assert.Throws<InvalidDataException>(() => Load([TestCluster, TypedefCluster(1, "First", "uint8"), user]));
        Assert.Contains("User.Value: the cluster 'Test' has no type 'LevelType'", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void WhenBitmapHasNoBaseType_ThenLoadingThrows()
    {
        // Arrange
        var cluster = TestCluster.Replace("\"kind\": \"bitmap\", \"base\": \"map8\",", "\"kind\": \"bitmap\",", StringComparison.Ordinal);

        // Act & Assert
        var exception = Assert.Throws<InvalidDataException>(() => Load([cluster]));
        Assert.Contains("Test.OptionsBitmap: the bitmap has no base type", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void WhenDisallowedBitIsOutsideTheWidthOfTheBitmap_ThenLoadingThrows()
    {
        // Arrange
        var cluster = TestCluster.Replace("{\"from\": 1, \"to\": 2, \"name\": \"Speed\", \"conformance\": \"mandatory\"}",
            "{\"from\": 1, \"to\": 2, \"name\": \"Speed\", \"conformance\": \"mandatory\"}, {\"from\": 9, \"to\": 9, \"name\": \"Old\", \"conformance\": \"disallowed\"}", StringComparison.Ordinal);

        // Act & Assert
        var exception = Assert.Throws<InvalidDataException>(() => Load([cluster]));
        Assert.Contains("Test.OptionsBitmap.Old: the bits 9 to 9 do not fit the 8 bits of map8", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void WhenTypeDoesNotExist_ThenLoadingThrowsWithThePath()
    {
        // Arrange
        var cluster = TestCluster.Replace("\"name\": \"Mode\", \"type\": \"ModeEnum\", \"nullable\"", "\"name\": \"Mode\", \"type\": \"MissingEnum\", \"nullable\"", StringComparison.Ordinal);

        // Act & Assert
        var exception = Assert.Throws<InvalidDataException>(() => Load([cluster]));
        Assert.Contains("Test.Mode: the type 'MissingEnum' does not exist", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void WhenElementWithoutTypeIsNotDeprecated_ThenLoadingThrowsWithThePath()
    {
        // Arrange
        var cluster = TestCluster.Replace("\"name\": \"Reserved\", \"conformance\": \"deprecated\"", "\"name\": \"Reserved\", \"conformance\": \"optional\"", StringComparison.Ordinal);

        // Act & Assert
        var exception = Assert.Throws<InvalidDataException>(() => Load([cluster]));
        Assert.Contains("Test.Reserved has no type", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void WhenTwoNamesConvertToTheSameIdentifier_ThenLoadingThrows()
    {
        // Arrange
        var cluster = TestCluster.Replace("\"name\": \"Manual\"", "\"name\": \"Automatic\", \"propertyName\": \"auto\"", StringComparison.Ordinal);

        // Act & Assert
        var exception = Assert.Throws<InvalidDataException>(() => Load([cluster]));
        Assert.Contains("'Auto' occurs more than once in Test.ModeEnum", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void WhenLoadingBuiltInModel_ThenClustersAndDeviceTypesAreGenerated()
    {
        // Act
        var model = DataModelLoader.LoadBuiltIn();

        // Assert
        Assert.Equal("1.6.1", model.Version);
        Assert.Contains(model.Clusters, cluster => cluster is { Name: "OnOff", Id: 0x0006 });
        Assert.Contains(model.Clusters, cluster => cluster is { Name: "CameraAvStreamManagement", Id: 0x0551 });
        Assert.Contains(model.DeviceTypes, deviceType => deviceType is { Name: "OnOffLight", Id: 0x0100 });
        var transportOptions = model.Clusters.Single(cluster => cluster.Name == "PushAvStreamTransport").DataTypes.OfType<StructDefinition>().Single(structType => structType.Name == "TransportOptionsStruct");
        Assert.Equal(PrimitiveType.ElapsedSeconds, transportOptions.Fields.Single(field => field.Name == "ExpiryTime").Type.Primitive);
        var groups = model.Clusters.Single(cluster => cluster.Name == "Groups");
        Assert.Equal([(0u, "AddGroup"), (0u, "AddGroupResponse"), (1u, "ViewGroup"), (1u, "ViewGroupResponse")],
            groups.Commands.Where(command => command.Id <= 1).Select(command => (command.Id, command.Name)));
    }

    private static string TypedefCluster(int id, string name, string underlying) => $$"""
        {"id": {{id}}, "name": "{{name}}", "revision": 1,
         "attributes": [{"id": 0, "name": "Value", "type": "LevelType", "conformance": "mandatory"}],
         "datatypes": [{"name": "LevelType", "kind": "alias", "base": "{{underlying}}"}]}
        """;

    internal static DataModelSource Source(IEnumerable<string> clusters) => DataModelSource.Parse($$"""{"specification": "test", "clusters": [{{string.Join(',', clusters)}}]}""");

    private static ClusterDefinition LoadSingle(string cluster) => Assert.Single(Load([cluster]).Clusters);

    private static DataModelDefinition Load(IEnumerable<string> clusters, GeneratorOverrides? overrides = null)
        => DataModelLoader.Load(Source(clusters), overrides ?? new GeneratorOverrides());
}
