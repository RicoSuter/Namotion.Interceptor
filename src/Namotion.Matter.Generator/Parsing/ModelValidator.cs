using Namotion.Matter.Generator.Model;

namespace Namotion.Matter.Generator.Parsing;

/// <summary>Checks that the generated names compile: unique in their scope and not equal to their containing type.</summary>
internal static class ModelValidator
{
    private static readonly string[] ConcreteMemberNames = ["Id", "Revision", "Feature", "Attributes", "Commands", "CommandNames", "Events"];

    private static readonly string[] ReservedPropertyNames =
        ["Read", "Write", "Equals", "GetHashCode", "ToString", "GetType", "EqualityContract", "Deconstruct", "PrintMembers", "MemberwiseClone"];

    public static void Validate(DataModelDefinition model)
    {
        EnsureUnique(model.Clusters.Select(cluster => cluster.Name).Append(model.Globals.Name).Append("DeviceTypes"), "the generated namespace", "class");
        EnsureUnique(model.DeviceTypes.Select(deviceType => deviceType.Name).Append("DeviceTypes").Append("GetName"), "DeviceTypes", "device type");
        foreach (var cluster in model.Clusters.Append(model.Globals))
        {
            Validate(cluster);
        }
    }

    private static void Validate(ClusterDefinition cluster)
    {
        var memberNames = cluster.DataTypes.Select(dataType => dataType.Name).ToList();
        if (cluster.Id is not null)
        {
            memberNames.AddRange(ConcreteMemberNames);
        }
        else if (cluster.Attributes.Count > 0)
        {
            memberNames.Add("Attributes");
        }

        EnsureUnique(memberNames.Append(cluster.Name), cluster.Name, "member");
        EnsureUnique(cluster.Features.Select(feature => feature.Name).Append("Feature"), $"{cluster.Name}.Feature", "feature");
        EnsureUnique(cluster.Attributes.Select(attribute => attribute.Name).Append("Attributes"), $"{cluster.Name}.Attributes", "attribute");
        EnsureUnique(cluster.Commands.Select(command => command.Name).Append("Commands").Append("CommandNames"), $"{cluster.Name}.Commands", "command");
        EnsureUnique(cluster.Events.Select(@event => @event.Name).Append("Events"), $"{cluster.Name}.Events", "event");
        foreach (var dataType in cluster.DataTypes)
        {
            EnsureUnique(GetMemberNames(dataType).Append(dataType.Name), $"{cluster.Name}.{dataType.Name}", "member");
        }
    }

    private static IEnumerable<string> GetMemberNames(DataTypeDefinition dataType) => dataType switch
    {
        EnumDefinition enumType => enumType.Items.Select(item => item.Name),
        BitmapDefinition bitmap => bitmap.Bitfields.Select(bitfield => bitfield.Name),
        StructDefinition structType => structType.Fields.Select(field => field.Name).Concat(ReservedPropertyNames),
        _ => []
    };

    private static void EnsureUnique(IEnumerable<string> names, string scope, string kind)
    {
        var duplicate = names.GroupBy(name => name, StringComparer.Ordinal).FirstOrDefault(group => group.Count() > 1);
        if (duplicate is not null)
        {
            throw new InvalidDataException(
                $"The {kind} name '{duplicate.Key}' occurs more than once in {scope}. Rename one through \"identifiers\" in overrides.json.");
        }
    }
}
