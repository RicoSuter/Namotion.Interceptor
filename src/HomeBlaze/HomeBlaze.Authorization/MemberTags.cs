using System.Collections.Immutable;

namespace HomeBlaze.Authorization;

/// <summary>
/// The tags <see cref="HomeBlazeMemberTagProvider"/> gives members, which rules select on.
/// </summary>
public static class MemberTags
{
    /// <summary>A property marked with <c>[State]</c>.</summary>
    public const string State = "state";

    /// <summary>A property marked with <c>[Configuration]</c>.</summary>
    public const string Configuration = "configuration";

    /// <summary>A configuration property marked as secret. An opt-in tag, see <see cref="OptIn"/>.</summary>
    public const string Secret = "secret";

    /// <summary>A method marked with <c>[Query]</c>.</summary>
    public const string Query = "query";

    /// <summary>A method marked with <c>[Operation]</c>.</summary>
    public const string Operation = "operation";

    /// <summary>An operation that requires the confirmation of a person.</summary>
    public const string RequiresConfirmation = "requires-confirmation";

    /// <summary>A property that can hold subjects.</summary>
    public const string Subjects = "subjects";

    /// <summary>An attribute of a property.</summary>
    public const string Attribute = "attribute";

    /// <summary>The metadata of a subject or, as an attribute, of a property.</summary>
    public const string Metadata = "metadata";

    /// <summary>An operation that only a person at a user interface can complete.</summary>
    public const string RequiresUserInterface = "requires-user-interface";

    /// <summary>
    /// A member of an <see cref="Authorization"/> or a <see cref="Role"/>: the roles and their rules. An opt-in tag, see
    /// <see cref="OptIn"/>.
    /// </summary>
    public const string AccessControl = "access-control";

    /// <summary>The tags that an allow rule covers without naming them, in the order above.</summary>
    public static readonly ImmutableArray<string> OptOut =
        [State, Configuration, Query, Operation, RequiresConfirmation, Subjects, Attribute, Metadata, RequiresUserInterface];

    /// <summary>
    /// The tags that an allow rule covers only when its tags name them, so that a built-in role or a rule without tags
    /// never covers their members. A member carries at most one of them.
    /// </summary>
    public static readonly ImmutableArray<string> OptIn = [Secret, AccessControl];

    /// <summary>Every tag: <see cref="OptOut"/> followed by <see cref="OptIn"/>.</summary>
    public static readonly ImmutableArray<string> All = [.. OptOut, .. OptIn];
}
