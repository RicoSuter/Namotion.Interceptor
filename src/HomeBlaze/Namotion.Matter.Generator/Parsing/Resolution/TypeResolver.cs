using Namotion.Matter.Generator.Model.Types;
using Namotion.Matter.Generator.Parsing.RawDataTypes;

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

        // matter.js qualifies a type of another cluster with that cluster's name.
        var dot = typeName.IndexOf('.', StringComparison.Ordinal);
        if (dot > 0)
        {
            return Resolve(FindQualifier(typeName[..dot], typeName, path), typeName[(dot + 1)..], null, path);
        }

        var (owner, dataType) = Find(scope, typeName, path);
        if (dataType is RawNumber number)
        {
            return Resolve(owner, number.Type, null, path);
        }

        var kind = dataType switch
        {
            RawEnum => TypeKind.Enum,
            RawBitmap => TypeKind.Bitmap,
            _ => TypeKind.Struct
        };

        return TypeReference.ForDeclared(kind, names.GetIdentifier($"{owner.Name}.{dataType.Name}", dataType.Name), owner.Name);
    }

    private ClassPlan FindQualifier(string clusterName, string typeName, string path)
        => planner.Plans.FirstOrDefault(candidate => candidate.SpecificationName == clusterName)
            ?? throw new InvalidDataException($"{path}: the cluster '{clusterName}' of the type '{typeName}' does not exist.");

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
