using System.Diagnostics;
using System.Text.Json;
using Namotion.Matter.Generator;
using Namotion.Matter.Generator.Model;
using Namotion.Matter.Generator.Model.Types;
using Namotion.Matter.Testing;

namespace Namotion.Matter.Tests.Integration;

/// <summary>
/// Compares every generated command, event and field name with the names of the matter.js model that matterjs-server
/// uses. The fixture installs the pinned packages this test reads the model from.
/// </summary>
[Collection(MatterServerCollection.Name)]
[Trait("Category", "Integration")]
public class MatterWireNameTests(MatterServerFixture fixture)
{
    [Fact]
    public async Task WhenComparingWithMatterJsModel_ThenEveryGeneratedWireNameMatches()
    {
        // Arrange
        Assert.NotNull(fixture.TcpUrl);
        var model = DataModelLoader.LoadBuiltIn();
        using var matterJs = JsonDocument.Parse(await DumpMatterJsNamesAsync());

        // Act
        var mismatches = new WireNameComparison(model).Compare(matterJs.RootElement);

        // Assert
        Assert.True(mismatches.Count == 0, string.Join('\n', mismatches));
    }

    private static async Task<string> DumpMatterJsNamesAsync()
    {
        using var process = Process.Start(new ProcessStartInfo("node", "dump-names.mjs")
        {
            WorkingDirectory = Path.Combine(AppContext.BaseDirectory, "Integration", "node"),
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        })!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        Assert.True(process.ExitCode == 0, await error);
        return await output;
    }

    private sealed class WireNameComparison(DataModelDefinition model)
    {
        private readonly Dictionary<(string Owner, string Name), StructDefinition> _structs = model.Clusters.Append(model.Globals)
            .SelectMany(cluster => cluster.DataTypes.OfType<StructDefinition>().Select(structType => (Key: (cluster.Name, structType.Name), structType)))
            .ToDictionary(entry => entry.Key, entry => entry.structType);

        private readonly List<string> _mismatches = [];

        public List<string> Compare(JsonElement matterJs)
        {
            var clusters = matterJs.GetProperty("clusters").EnumerateArray().ToDictionary(cluster => cluster.GetProperty("id").GetUInt32());
            foreach (var cluster in model.Clusters.Where(cluster => cluster.Id is not null))
            {
                if (clusters.TryGetValue(cluster.Id!.Value, out var matterJsCluster))
                {
                    Compare(cluster, matterJsCluster);
                }
                else
                {
                    _mismatches.Add($"{cluster.Name}: the cluster is missing in matter.js");
                }
            }

            return _mismatches;
        }

        private void Compare(ClusterDefinition cluster, JsonElement matterJsCluster)
        {
            var attributes = matterJsCluster.GetProperty("attributes").EnumerateArray().ToDictionary(attribute => attribute.GetProperty("id").GetUInt32());
            foreach (var attribute in cluster.Attributes)
            {
                var path = $"{cluster.Name}.{attribute.Name}";
                if (Find(attributes, attribute.Id, path) is { } matterJsAttribute)
                {
                    CompareNested(attribute.Type, matterJsAttribute.GetProperty("fields"), path);
                }
            }

            var commands = matterJsCluster.GetProperty("commands").EnumerateArray()
                .ToDictionary(command => (command.GetProperty("id").GetUInt32(), command.GetProperty("isRequest").GetBoolean()));
            foreach (var command in cluster.Commands)
            {
                var path = $"{cluster.Name}.{command.Name}";
                if (Find(commands, (command.Id, command.IsRequest), path) is { } matterJsCommand)
                {
                    CompareName(command.WireName, matterJsCommand, path);
                    CompareFields(command.Fields, matterJsCommand.GetProperty("fields"), path);
                }
            }

            var events = matterJsCluster.GetProperty("events").EnumerateArray().ToDictionary(@event => @event.GetProperty("id").GetUInt32());
            foreach (var @event in cluster.Events)
            {
                var path = $"{cluster.Name}.{@event.Name}";
                if (Find(events, @event.Id, path) is { } matterJsEvent)
                {
                    CompareName(@event.WireName, matterJsEvent, path);
                    CompareFields(@event.Fields, matterJsEvent.GetProperty("fields"), path);
                }
            }
        }

        private void CompareFields(IReadOnlyList<FieldDefinition> fields, JsonElement matterJsFields, string path)
        {
            var byId = matterJsFields.EnumerateArray().ToDictionary(field => field.GetProperty("id").GetUInt32());
            foreach (var field in fields)
            {
                var fieldPath = $"{path}.{field.Name}";
                if (Find(byId, field.Id, fieldPath) is { } matterJsField)
                {
                    CompareName(field.WireName, matterJsField, fieldPath);
                    CompareNested(field.Type, matterJsField.GetProperty("fields"), fieldPath);
                }
            }
        }

        private void CompareNested(TypeReference type, JsonElement matterJsFields, string path)
        {
            var entryType = type.EntryType ?? type;
            if (entryType.Kind == TypeKind.Struct)
            {
                CompareFields(_structs[(entryType.Owner!, entryType.Name)].Fields, matterJsFields, path);
            }
        }

        private void CompareName(string wireName, JsonElement matterJsElement, string path)
        {
            var matterJsName = matterJsElement.GetProperty("name").GetString();
            if (matterJsName != wireName)
            {
                _mismatches.Add($"{path}: generated '{wireName}', matter.js '{matterJsName}'");
            }
        }

        private JsonElement? Find<TKey>(Dictionary<TKey, JsonElement> elements, TKey key, string path)
            where TKey : notnull
        {
            if (elements.TryGetValue(key, out var element))
            {
                return element;
            }

            _mismatches.Add($"{path}: missing in matter.js");
            return null;
        }
    }
}
