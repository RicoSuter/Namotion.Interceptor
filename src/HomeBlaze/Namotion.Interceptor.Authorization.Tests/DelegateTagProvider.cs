using System.Collections.Immutable;
using Namotion.Interceptor.Registry.Abstractions;

namespace Namotion.Interceptor.Authorization.Tests;

internal sealed class DelegateTagProvider(
    Func<RegisteredSubjectProperty, ImmutableArray<string>> getTags,
    ImmutableArray<string> optOutTags,
    ImmutableArray<string> optInTags = default) : IMemberTagProvider
{
    public ImmutableArray<string> OptOutTags => optOutTags;

    public ImmutableArray<string> OptInTags => optInTags;

    public ImmutableArray<string> GetTags(RegisteredSubjectProperty member) => getTags(member);
}

internal static class TestTags
{
    /// <summary>
    /// Attributes are tagged attribute, subject-holding properties subjects, Password state and secret, every other member
    /// state; these four are the opt-out tags.
    /// </summary>
    public static readonly IMemberTagProvider Default = new DelegateTagProvider(GetDefaultTags, ["attribute", "subjects", "state", "secret"]);

    private static ImmutableArray<string> GetDefaultTags(RegisteredSubjectProperty member)
    {
        if (member.IsAttribute)
        {
            return ["attribute"];
        }

        if (member.CanContainSubjects)
        {
            return ["subjects"];
        }

        return member.Name == "Password" ? ["state", "secret"] : ["state"];
    }
}
