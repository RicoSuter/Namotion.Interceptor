using Namotion.Matter.Generator.Model;
using Namotion.Matter.Generator.Parsing.Raw;
using Namotion.Matter.Generator.Parsing.Resolution;

namespace Namotion.Matter.Generator.Parsing;

/// <summary>Resolves the raw data model into the generated classes.</summary>
internal static class DataModelBuilder
{
    public static DataModelDefinition Build(DataModelSource source, GeneratorOverrides overrides)
    {
        var raw = MatterJsModelReader.Read(source.Model);
        var names = new NameResolver(overrides, raw.PropertyNames);
        raw = TypeOverrideApplier.Apply(raw, overrides, names);
        var planner = new ClassPlanner(raw.Clusters, raw.GlobalTypes, names);
        var types = new TypeResolver(planner, names);
        var localTimes = new LocalTimeResolver(overrides);
        var factory = new DefinitionFactory(types, names, new PayloadPlanner(types, names, raw.SharedCommandPayloads), localTimes);

        var classes = planner.Plans.Select(factory.CreateClass).ToList();
        var globals = factory.CreateClass(planner.Globals) with
        {
            Attributes = raw.GlobalAttributes.Select(attribute => factory.CreateAttribute(planner.Globals, attribute)).ToArray()
        };

        // Classes of shared types and the globals keep only the types that concrete clusters use.
        var referenced = ReferencedTypes.Collect([.. classes, globals]);
        var model = new DataModelDefinition(
            source.Version,
            classes
                .Select(cluster => cluster.Id is null ? KeepReferenced(cluster, referenced) : cluster)
                .Where(cluster => cluster.Id is not null || cluster.DataTypes.Count > 0)
                .OrderBy(cluster => cluster.Name, StringComparer.Ordinal)
                .ToArray(),
            KeepReferenced(globals, referenced),
            raw.DeviceTypes
                .OrderBy(deviceType => deviceType.Id)
                .Select(deviceType => new DeviceTypeDefinition(deviceType.Id, names.GetIdentifier($"DeviceTypes.{deviceType.Name}", deviceType.Name), deviceType.Name, deviceType.Revision))
                .ToArray());

        names.EnsureEveryOverrideMatched();
        localTimes.EnsureEveryEntryMatched();
        ModelValidator.Validate(model);
        return model;
    }

    private static ClusterDefinition KeepReferenced(ClusterDefinition cluster, HashSet<(string Owner, string Name)> referenced)
        => cluster with { DataTypes = cluster.DataTypes.Where(dataType => referenced.Contains((cluster.Name, dataType.Name))).ToArray() };
}
