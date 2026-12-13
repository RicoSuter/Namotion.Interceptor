using System.Collections.Immutable;
using Namotion.Interceptor.Registry.Abstractions;

namespace Namotion.Interceptor.Authorization;

/// <summary>
/// Supplies the tags of a member, which rules select on with <see cref="PermissionRule.Tags"/>, and declares the tags a
/// rule may name: the <see cref="OptOutTags"/> and the <see cref="OptInTags"/>.
/// </summary>
public interface IMemberTagProvider
{
    /// <summary>
    /// Gets the tags that an allow rule covers without naming them, such as the tags of state or configuration, compared
    /// ignoring case. A default array reads as empty.
    /// </summary>
    /// <remarks>Read once by <see cref="AuthorizationDefinition.Create"/>; a rule naming a tag in neither list fails compilation.</remarks>
    ImmutableArray<string> OptOutTags { get; }

    /// <summary>
    /// Gets the tags that only an allow rule naming them covers: a member carrying one is covered only by an allow rule
    /// whose <see cref="PermissionRule.Tags"/> names every opt-in tag of the member; deny rules are unaffected. Compared
    /// ignoring case, none also an opt-out tag, at most 64. A default array reads as empty.
    /// </summary>
    /// <remarks>Read once by <see cref="AuthorizationDefinition.Create"/>.</remarks>
    ImmutableArray<string> OptInTags { get; }

    /// <summary>
    /// Gets the tags of a member, compared ignoring case; never a default array, an empty one for a member without tags, and never containing a null tag.
    /// </summary>
    /// <remarks>
    /// Called on every evaluation of a rule with tags and, when the definition has opt-in tags, of a question that an
    /// allow rule matched, possibly concurrently, so an implementation caches what is expensive to derive.
    /// </remarks>
    ImmutableArray<string> GetTags(RegisteredSubjectProperty member);
}
