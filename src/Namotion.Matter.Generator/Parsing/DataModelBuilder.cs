using Namotion.Matter.Generator.Model;

namespace Namotion.Matter.Generator.Parsing;

/// <summary>Resolves the raw data model into the generated classes.</summary>
internal static class DataModelBuilder
{
    public static DataModelDefinition Build(DataModelSource source, GeneratorOverrides overrides)
    {
        var raw = MatterJsModelReader.Read(source.Model);
        var names = new NameResolver(overrides, raw.PropertyNames);
        overrides = WithSharedCommandPayloads(overrides, raw, names);
        var planner = new ClassPlanner(raw.Clusters, raw.GlobalTypes, overrides, names);
        var types = new TypeResolver(planner, names);
        var factory = new DefinitionFactory(types, names, new PayloadPlanner(types, names, overrides));

        var classes = planner.Plans.Where(plan => !plan.IsExcluded).Select(factory.CreateClass).ToList();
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
                .Select(deviceType => new DeviceTypeDefinition(deviceType.Id, names.GetIdentifier($"DeviceTypes.{deviceType.Name}", deviceType.Name), deviceType.Name, deviceType.Revision, deviceType.DeviceClass))
                .ToArray());

        ModelValidator.Validate(model);
        return model;
    }

    // matter.js gives a command that takes another command's fields that command as its type.
    private static GeneratorOverrides WithSharedCommandPayloads(GeneratorOverrides overrides, RawModel raw, NameResolver names)
    {
        var shared = new Dictionary<string, string>(overrides.SharedCommandPayloads);
        foreach (var ((cluster, command), source) in raw.SharedCommandPayloads)
        {
            shared[$"{names.GetIdentifier(cluster)}.{command}"] = source;
        }

        return new GeneratorOverrides { ExcludedClusters = overrides.ExcludedClusters, SharedCommandPayloads = shared, WireNames = overrides.WireNames, Identifiers = overrides.Identifiers };
    }

    private static ClusterDefinition KeepReferenced(ClusterDefinition cluster, HashSet<(string Owner, string Name)> referenced)
        => cluster with { DataTypes = cluster.DataTypes.Where(dataType => referenced.Contains((cluster.Name, dataType.Name))).ToArray() };
}
