using System.Globalization;
using System.Text;

namespace HomeBlaze.Authentication.Internal;

/// <summary>The outcome of a write of <see cref="UserDatabase"/>.</summary>
/// <param name="Error">Why the database refused the write; null when it was committed.</param>
/// <param name="InitialPassword">The initial password the write created, or null.</param>
/// <param name="McpKey">The key the write created, or null.</param>
/// <param name="User">The added or changed user as written, or null.</param>
internal readonly record struct CommitResult(string? Error, string? InitialPassword = null, string? McpKey = null, UserEntry? User = null)
{
    // The secrets never reach a log or a debugger display through ToString.
    private bool PrintMembers(StringBuilder builder)
    {
        builder.Append(CultureInfo.InvariantCulture, $"Error = {Error}, HasInitialPassword = {InitialPassword is not null}, UserId = {User?.Id}, HasMcpKey = {McpKey is not null}");
        return true;
    }
}
