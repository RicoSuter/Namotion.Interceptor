namespace HomeBlaze.Authorization;

/// <summary>The built-in users, which stand for visitors who are not signed in and for the external MCP endpoint.</summary>
public static class BuiltInUsers
{
    /// <summary>The name of the built-in user of visitors who are not signed in.</summary>
    public const string AnonymousName = "anonymous";

    /// <summary>The name of the built-in user of the external MCP endpoint.</summary>
    public const string McpName = "mcp";

    /// <summary>Whether <paramref name="name"/> is the name of a built-in user.</summary>
    public static bool IsBuiltIn(string name) =>
        string.Equals(name, AnonymousName, StringComparison.Ordinal) ||
        string.Equals(name, McpName, StringComparison.Ordinal);

    /// <summary>
    /// Gets the kind of the user named <paramref name="userName"/>: <see cref="PrincipalKind.Anonymous"/> for
    /// <see cref="AnonymousName"/>, <see cref="PrincipalKind.NonHuman"/> for <see cref="McpName"/>, else
    /// <see cref="PrincipalKind.Person"/>.
    /// </summary>
    public static PrincipalKind GetPrincipalKind(string userName)
    {
        if (string.Equals(userName, AnonymousName, StringComparison.Ordinal))
        {
            return PrincipalKind.Anonymous;
        }

        return string.Equals(userName, McpName, StringComparison.Ordinal) ? PrincipalKind.NonHuman : PrincipalKind.Person;
    }
}
