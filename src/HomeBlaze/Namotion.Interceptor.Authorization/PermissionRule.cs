using System.Collections.Immutable;
using System.Text;
using System.Text.Json.Serialization;
using Namotion.Interceptor.Authorization.Internal;

namespace Namotion.Interceptor.Authorization;

/// <summary>
/// Selectors and actions of one rule. The rule applies to an action on a member when the action is listed and every
/// selector that is not empty matches. Whether the rule allows or denies is decided by the list of
/// <see cref="AuthorizationRole"/> it is in. The lists are never default. Unknown JSON properties are rejected.
/// </summary>
/// <remarks>
/// Two instances are equal when every property is equal element by element, tags and actions ignoring case like matching,
/// the other selector values exactly. A repeated JSON property is rejected only by options with
/// <see cref="System.Text.Json.JsonSerializerOptions.AllowDuplicateProperties"/> set to false, such as strict ones; other
/// options keep the last value, so a repeated selector can make an allow rule apply everywhere.
/// </remarks>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record PermissionRule
{
    /// <summary>
    /// Gets the path patterns, each matching a member's whole path, the path of its subject followed by the member's
    /// segment; empty for everywhere. Patterns use the syntax of the path provider given to
    /// <see cref="AuthorizationDefinition.Create"/> and start at the configured root without a leading separator, as the
    /// registry writes paths; <c>*</c> alone matches one segment, <c>**</c> zero or more, and <c>*</c> inside a segment
    /// or index is a glob over its text. A pattern for a branch ends in <c>**</c>. The selector matches when any pattern
    /// matches.
    /// </summary>
    /// <remarks>
    /// A subject reachable by several paths matches when any of them does. When its paths cannot all be listed, an allow
    /// matches only through the listed ones and a deny fails closed, except for location-independent patterns such as
    /// <c>**.TurnOn</c>; see "Subjects with several paths" in docs/authorization.md.
    /// </remarks>
    public ImmutableArray<string> Paths { get; init => field = value.IsDefault ? [] : value; } = [];

    /// <summary>
    /// Gets the full names of types or interfaces the member's subject is assignable to, as <see cref="Type.FullName"/>
    /// spells them and compared case-sensitively, such as <c>MyApp.Devices.ILight</c> or <c>MyApp.Outer+Nested</c> for a
    /// nested type; empty for any type. A full type name is the namespace and the type name, C# identifiers separated by
    /// <c>.</c>, with <c>+</c> before each nested type and no <c>.</c> after it, and has no generic arguments, assembly or
    /// wildcards; any other value makes the rule fail to compile. A type in the global namespace cannot be selected; use
    /// paths or tags.
    /// </summary>
    /// <remarks>
    /// In a trimmed application, trimming can remove the implementation of an interface that no code uses, so a rule
    /// naming such an interface may not match.
    /// </remarks>
    public ImmutableArray<string> Types { get; init => field = value.IsDefault ? [] : value; } = [];

    /// <summary>Gets the tags a member must all carry, compared ignoring case; empty for any.</summary>
    public ImmutableArray<string> Tags { get; init => field = value.IsDefault ? [] : value; } = [];

    /// <summary>Gets the actions the rule applies to; at least one.</summary>
    public ImmutableArray<PermissionAction> Actions { get; init => field = value.IsDefault ? [] : value; } = [];

    /// <summary>Whether every property of <paramref name="other"/> is equal element by element, in order.</summary>
    public bool Equals(PermissionRule? other)
        => ReferenceEquals(this, other) ||
           (other is not null &&
            SequenceEquality.AreEqual(Paths, other.Paths, StringComparer.Ordinal) &&
            SequenceEquality.AreEqual(Types, other.Types, StringComparer.Ordinal) &&
            SequenceEquality.AreEqual(Tags, other.Tags, StringComparer.OrdinalIgnoreCase) &&
            SequenceEquality.AreEqual(Actions, other.Actions));

    /// <summary>
    /// Gets the actions followed by each selector that is not empty, such as <c>read, write · paths: Devices.**</c>, or
    /// the actions alone for a rule that applies everywhere.
    /// </summary>
    public override string ToString()
    {
        var builder = new StringBuilder(string.Join(", ", Actions));
        AppendSelector(builder, "paths", Paths);
        AppendSelector(builder, "types", Types);
        AppendSelector(builder, "tags", Tags);
        return builder.ToString();
    }

    private static void AppendSelector(StringBuilder builder, string name, ImmutableArray<string> values)
    {
        if (!values.IsEmpty)
        {
            builder.Append(" · ").Append(name).Append(": ").AppendJoin(", ", values);
        }
    }

    public override int GetHashCode()
    {
        var hash = new HashCode();
        SequenceEquality.AddTo(ref hash, Paths, StringComparer.Ordinal);
        SequenceEquality.AddTo(ref hash, Types, StringComparer.Ordinal);
        SequenceEquality.AddTo(ref hash, Tags, StringComparer.OrdinalIgnoreCase);
        SequenceEquality.AddTo(ref hash, Actions);
        return hash.ToHashCode();
    }
}
