using Namotion.Matter.Generator.Model.Types;
using Namotion.Matter.Generator.Parsing.Raw.DataTypes;

namespace Namotion.Matter.Generator.Parsing.Resolution;

/// <summary>
/// Resolves type names, declared types and typedefs alike, in the scope of a class: its own and its bases'
/// declarations, then the globals, then the one other cluster that declares the name.
/// </summary>
internal sealed class TypeResolver(ClassPlanner planner, NameResolver names)
{
    public static (ClassPlan Owner, RawDataType DataType)? FindInChain(ClassPlan plan, string name)
    {
        foreach (var candidate in plan.SelfAndBases())
        {
            if (candidate.Declared.TryGetValue(name, out var dataType))
            {
                return (candidate, dataType);
            }
        }

        return null;
    }

    public TypeReference Resolve(ClassPlan scope, string? typeName, string? entryTypeName, string path)
    {
        if (typeName is null)
        {
            throw new InvalidDataException($"{path} has no type.");
        }

        if (typeName == "list")
        {
            return TypeReference.ForList(Resolve(scope, entryTypeName ?? throw new InvalidDataException($"{path} is a list without entry type."), null, path + "[]"));
        }

        var primitive = MatterTypes.GetPrimitive(typeName);
        if (primitive != PrimitiveType.None)
        {
            return TypeReference.ForPrimitive(typeName, primitive);
        }

        // matter.js qualifies a type of another cluster with that cluster's name; only that cluster and its bases apply.
        var dot = typeName.IndexOf('.', StringComparison.Ordinal);
        var (owner, dataType) = dot > 0 ? FindQualified(typeName[..dot], typeName[(dot + 1)..], path) : Find(scope, typeName, path);
        if (dataType is RawNumber number)
        {
            return Resolve(owner, number.Type, null, path);
        }

        var name = names.GetIdentifier($"{owner.Name}.{dataType.Name}", dataType.Name);
        return dataType switch
        {
            RawEnum => TypeReference.ForDeclared(TypeKind.Enum, name, owner.Name),
            RawBitmap bitmap => TypeReference.ForBitmap(name, owner.Name, bitmap.GetUnderlying($"{owner.Name}.{dataType.Name}").Underlying),
            _ => TypeReference.ForDeclared(TypeKind.Struct, name, owner.Name)
        };
    }

    private (ClassPlan Owner, RawDataType DataType) FindQualified(string clusterName, string name, string path)
    {
        var cluster = planner.Plans.FirstOrDefault(candidate => candidate.SpecificationName == clusterName)
            ?? throw new InvalidDataException($"{path}: the cluster '{clusterName}' of the type '{clusterName}.{name}' does not exist.");
        foreach (var plan in cluster.SelfAndBases())
        {
            if (Lookup(plan, name) is { } dataType)
            {
                return (plan, dataType);
            }
        }

        throw new InvalidDataException($"{path}: the cluster '{clusterName}' has no type '{name}'.");
    }

    private (ClassPlan Owner, RawDataType DataType) Find(ClassPlan scope, string name, string path)
    {
        foreach (var plan in scope.SelfAndBases().Append(planner.Globals))
        {
            if (Lookup(plan, name) is { } dataType)
            {
                return (plan, dataType);
            }
        }

        var owners = planner.Plans.Where(plan => Lookup(plan, name) is not null).ToArray();
        return owners switch
        {
            [var owner] => (owner, Lookup(owner, name)!),
            [] => throw new InvalidDataException($"{path}: the type '{name}' does not exist."),
            _ => throw new InvalidDataException($"{path}: the type '{name}' is declared by several clusters: {string.Join(", ", owners.Select(owner => owner.Name))}.")
        };
    }

    private static RawDataType? Lookup(ClassPlan plan, string name)
        => plan.Declared.TryGetValue(name, out var declared) ? declared : plan.Typedefs.GetValueOrDefault(name);
}
