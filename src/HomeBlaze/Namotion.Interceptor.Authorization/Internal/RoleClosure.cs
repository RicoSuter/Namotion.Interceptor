namespace Namotion.Interceptor.Authorization.Internal;

/// <summary>Resolves role names to the roles they name and every role those include, each once, included roles first.</summary>
internal static class RoleClosure
{
    /// <summary>Indexes the roles by name ordinally, after checking that every role has a valid and unique name.</summary>
    public static Dictionary<string, AuthorizationRole> Index(IReadOnlyCollection<AuthorizationRole> roles)
    {
        var rolesByName = new Dictionary<string, AuthorizationRole>(StringComparer.Ordinal);
        foreach (var role in roles)
        {
            if (role is null)
            {
                throw new AuthorizationException("A role is null.");
            }

            SelectorText.ThrowIfInvalid(role.Name, "A role has no name.", "Role name '{0}' has leading or trailing whitespace or an invisible character.");

            if (!rolesByName.TryAdd(role.Name, role))
            {
                throw new AuthorizationException($"Role '{role.Name}' is defined more than once.");
            }
        }

        return rolesByName;
    }

    public static List<CompiledRole> Resolve(IReadOnlyDictionary<string, CompiledRole> rolesByName, IReadOnlyCollection<string> roleNames)
    {
        var result = new List<CompiledRole>();
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var path = new List<string>();
        foreach (var name in roleNames)
        {
            Visit(name, rolesByName, result, visited, path);
        }

        return result;
    }

    private static CompiledRole Lookup(string? name, IReadOnlyDictionary<string, CompiledRole> rolesByName, List<string> path)
    {
        if (path.Count == 0)
        {
            SelectorText.ThrowIfInvalid(name, "A role name is empty.", "Role name '{0}' has leading or trailing whitespace or an invisible character.");
        }
        else
        {
            SelectorText.ThrowIfInvalid(
                name,
                "Role '{1}' includes a role with no name.",
                "Role '{1}' includes '{0}', which has leading or trailing whitespace or an invisible character.",
                owner: path[^1]);
        }

        if (!rolesByName.TryGetValue(name, out var role))
        {
            throw new AuthorizationException(path.Count == 0
                ? $"Role '{name}' is not defined."
                : $"Role '{path[^1]}' includes '{name}', which is not defined.");
        }

        return role;
    }

    private static void Visit(
        string? name,
        IReadOnlyDictionary<string, CompiledRole> rolesByName,
        List<CompiledRole> result,
        HashSet<string> visited,
        List<string> path)
    {
        var compiled = Lookup(name, rolesByName, path);
        var role = compiled.Role;

        var cycleStart = path.FindIndex(entry => string.Equals(entry, role.Name, StringComparison.Ordinal));
        if (cycleStart >= 0)
        {
            var cycle = string.Join(" > ", path.Skip(cycleStart).Append(role.Name));
            throw new AuthorizationException($"Role '{role.Name}' includes itself: {cycle}.");
        }

        if (!visited.Add(role.Name))
        {
            return;
        }

        // The path holds the principal's role plus one entry per include level.
        path.Add(role.Name);
        if (path.Count > Limits.MaxIncludeDepth + 1)
        {
            throw new AuthorizationException($"Role '{role.Name}' is nested more than {Limits.MaxIncludeDepth} levels deep.");
        }

        if (!role.Includes.IsDefaultOrEmpty)
        {
            foreach (var include in role.Includes)
            {
                Visit(include, rolesByName, result, visited, path);
            }
        }

        path.RemoveAt(path.Count - 1);
        result.Add(compiled);
    }
}
