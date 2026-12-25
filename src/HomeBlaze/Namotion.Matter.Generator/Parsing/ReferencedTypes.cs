using Namotion.Matter.Generator.Model;
using Namotion.Matter.Generator.Model.Types;

namespace Namotion.Matter.Generator.Parsing;

/// <summary>Collects the declared types that concrete clusters use, directly or through struct fields.</summary>
internal sealed class ReferencedTypes
{
    private readonly Dictionary<(string Owner, string Name), StructDefinition> _structs;
    private readonly HashSet<(string Owner, string Name)> _referenced = [];

    private ReferencedTypes(IEnumerable<ClusterDefinition> all)
    {
        _structs = all
            .SelectMany(cluster => cluster.DataTypes.OfType<StructDefinition>().Select(structType => (Key: (cluster.Name, structType.Name), structType)))
            .ToDictionary(entry => entry.Key, entry => entry.structType);
    }

    /// <summary>Gets the (owner, name) of every type the concrete clusters among <paramref name="all"/> use.</summary>
    public static HashSet<(string Owner, string Name)> Collect(IReadOnlyList<ClusterDefinition> all)
    {
        var collector = new ReferencedTypes(all);
        foreach (var cluster in all.Where(cluster => cluster.Id is not null))
        {
            collector.Visit(cluster);
        }

        return collector._referenced;
    }

    private void Visit(ClusterDefinition cluster)
    {
        var types = cluster.Attributes.Select(attribute => attribute.Type)
            .Concat(cluster.Commands.SelectMany(command => command.Fields).Select(field => field.Type))
            .Concat(cluster.Events.SelectMany(@event => @event.Fields).Select(field => field.Type))
            .Concat(cluster.Commands.Select(command => command.Payload).OfType<TypeReference>())
            .Concat(cluster.Events.Select(@event => @event.Payload).OfType<TypeReference>())
            .Concat(cluster.DataTypes.Select(dataType => TypeReference.ForDeclared(TypeKind.Struct, dataType.Name, cluster.Name)));
        foreach (var type in types)
        {
            Visit(type);
        }
    }

    private void Visit(TypeReference type)
    {
        if (type.EntryType is not null)
        {
            Visit(type.EntryType);
        }
        else if (type.Owner is not null && _referenced.Add((type.Owner, type.Name)) && _structs.TryGetValue((type.Owner, type.Name), out var structType))
        {
            foreach (var field in structType.Fields)
            {
                Visit(field.Type);
            }
        }
    }
}
