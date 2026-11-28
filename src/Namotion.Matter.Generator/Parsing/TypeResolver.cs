using Namotion.Matter.Generator.Model;

namespace Namotion.Matter.Generator.Parsing;

/// <summary>
/// Resolves type names in the scope of a class: its own and its bases' declarations, then the globals, then the one
/// other cluster that declares the name.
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

        if (FindTypedef(scope, typeName) is { } underlying)
        {
            return Resolve(scope, underlying, null, path);
        }

        var (owner, dataType) = FindDeclared(scope, typeName, path);
        var kind = dataType switch
        {
            RawEnum => TypeKind.Enum,
            RawBitmap => TypeKind.Bitmap,
            _ => TypeKind.Struct
        };

        return new TypeReference(kind, names.GetIdentifier($"{owner.Name}.{dataType.Name}", dataType.Name), owner.Name, PrimitiveType.None, null);
    }

    private ClassPlan FindQualifier(string clusterName, string typeName, string path)
    {
        var plan = planner.Plans.FirstOrDefault(candidate => candidate.SpecificationName == clusterName)
            ?? throw new InvalidDataException($"{path}: the cluster '{clusterName}' of the type '{typeName}' does not exist.");
        return plan.IsExcluded
            ? throw new InvalidDataException($"{path}: the type '{typeName}' is declared by the excluded cluster '{plan.Name}'.")
            : plan;
    }

    private (ClassPlan Owner, RawDataType DataType) FindDeclared(ClassPlan scope, string name, string path)
    {
        if (FindInChain(scope, name) is { } local)
        {
            return local;
        }

        if (planner.Globals.Declared.TryGetValue(name, out var global))
        {
            return (planner.Globals, global);
        }

        var owners = planner.Plans.Where(plan => plan.Declared.ContainsKey(name)).ToArray();
        return owners switch
        {
            [{ IsExcluded: false } owner] => (owner, owner.Declared[name]),
            [{ IsExcluded: true } owner] => throw new InvalidDataException($"{path}: the type '{name}' is declared by the excluded cluster '{owner.Name}'."),
            [] => throw new InvalidDataException($"{path}: the type '{name}' does not exist."),
            _ => throw new InvalidDataException($"{path}: the type '{name}' is declared by several clusters: {string.Join(", ", owners.Select(owner => owner.Name))}.")
        };
    }

    private string? FindTypedef(ClassPlan scope, string name)
        => scope.SelfAndBases().Append(planner.Globals).Concat(planner.Plans)
            .Select(plan => plan.Typedefs.GetValueOrDefault(name))
            .FirstOrDefault(type => type is not null);
}
