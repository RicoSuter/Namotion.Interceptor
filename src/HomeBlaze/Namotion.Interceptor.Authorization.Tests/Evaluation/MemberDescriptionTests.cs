using System.Collections.Immutable;
using Namotion.Interceptor.Authorization.Tests.Models;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Testing;
using static Namotion.Interceptor.Authorization.Tests.Policies;
using static Namotion.Interceptor.Authorization.Tests.TestGraph;

namespace Namotion.Interceptor.Authorization.Tests.Evaluation;

public class MemberDescriptionTests
{
    private const string PropertyName = "Note";
    private const string AttributedProperty = nameof(Light.Brightness);

    private static readonly ImmutableArray<string> PropertyTags = ["note"];
    private static readonly ImmutableArray<string> AttributeTags = ["attribute", "note"];

    private static readonly ImmutableArray<string> DeclaredTags = ["note", "attribute", "other"];

    private static readonly IMemberTagProvider Tags = new DelegateTagProvider(GetTags, DeclaredTags);

    // The state of the subject that holds the member.
    public enum SubjectState
    {
        Root,
        OnePath,
        SeveralPaths,
        PathThroughAnExcludedProperty,
        TooManyPaths,
        Detached
    }

    // A rule with one selector, and whether it matches the property as an allow and as a deny rule in each state. Only
    // rules with location-dependent paths differ between the two, as a deny fails closed when the paths are incomplete.
    public static TheoryData<string, string, SubjectState, bool, bool> Cases()
    {
        var data = new TheoryData<string, string, SubjectState, bool, bool>();
        foreach (var state in Enum.GetValues<SubjectState>())
        {
            var isComplete = state is SubjectState.Root or SubjectState.OnePath or SubjectState.SeveralPaths;
            var hasPath = isComplete || state == SubjectState.TooManyPaths;
            data.Add("tags", "NOTE", state, true, true);
            data.Add("tags", "attribute", state, false, false);
            data.Add("tags", "other", state, false, false);
            data.Add("types", typeof(Light).FullName!, state, true, true);
            data.Add("types", typeof(ILight).FullName!, state, true, true);
            data.Add("types", typeof(Room).FullName!, state, false, false);
            data.Add("paths", "**", state, true, true);
            data.Add("paths", "**/" + PropertyName, state, true, true);
            data.Add("paths", "**/*" + PropertyName, state, true, true);
            data.Add("paths", "**/note", state, false, false);
            data.Add("paths", "**/" + AttributedProperty, state, false, false);
            data.Add("paths", "*/**", state, hasPath, true);
            data.Add("paths", PropertyName, state, state == SubjectState.Root, !isComplete || state == SubjectState.Root);
            data.Add("paths", "Spare/" + PropertyName, state, state is SubjectState.OnePath or SubjectState.SeveralPaths, state != SubjectState.Root);
            data.Add("paths", "Spare/" + AttributedProperty, state, false, false);

            // The kitchen is the first parent of the light, so its path is listed also when there are too many.
            data.Add("paths", "Rooms[Kitchen]/Lights/*", state, state is SubjectState.SeveralPaths or SubjectState.TooManyPaths, state is not (SubjectState.Root or SubjectState.OnePath));
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void WhenAPropertyIsDescribed_ThenItIsDecidedAsTheAddedProperty(
        string selector, string value, SubjectState state, bool allowMatches, bool denyMatches)
    {
        // Arrange
        var (parent, root) = CreateParent(state, addMembers: false);
        var (otherParent, otherRoot) = CreateParent(state, addMembers: true);
        var (allow, deny) = CompileAllowAndDeny(selector, value, state, root);
        var (otherAllow, otherDeny) = CompileAllowAndDeny(selector, value, state, otherRoot);
        var member = otherParent.TryGetProperty(PropertyName)!;
        var description = new MemberDescription(parent, PropertyTags, PropertyName);
        var membersBefore = parent.Properties;

        // Act
        var isAllowedByAllow = allow.IsAllowed(description, PermissionAction.Write);
        var isAllowedByDeny = deny.IsAllowed(description, PermissionAction.Write);

        // Assert
        Assert.Equal(allowMatches, isAllowedByAllow);
        Assert.Equal(!denyMatches, isAllowedByDeny);
        Assert.Equal(otherAllow.CanWrite(member), isAllowedByAllow);
        Assert.Equal(otherDeny.CanWrite(member), isAllowedByDeny);
        Assert.Equal(membersBefore.AsEnumerable(), parent.Properties.AsEnumerable());
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void WhenAnAttributeIsDescribed_ThenItIsDecidedAsTheAddedAttribute(
        string selector, string value, SubjectState state, bool allowMatchesProperty, bool denyMatchesProperty)
    {
        // Arrange
        var (parent, root) = CreateParent(state, addMembers: false);
        var (otherParent, otherRoot) = CreateParent(state, addMembers: true);
        var (allow, deny) = CompileAllowAndDeny(selector, value, state, root);
        var (otherAllow, otherDeny) = CompileAllowAndDeny(selector, value, state, otherRoot);
        var member = otherParent.TryGetProperty(AttributedProperty)!.TryGetAttribute(PropertyName)!;
        var description = new MemberDescription(parent, AttributeTags, PropertyName);
        var membersBefore = parent.Properties;

        // Act
        var isAllowedByAllow = allow.IsAllowed(description, PermissionAction.Write);
        var isAllowedByDeny = deny.IsAllowed(description, PermissionAction.Write);

        // Assert
        // The attribute differs from the property in its tags only, as its segment is the same.
        var isTagOfAttribute = selector == "tags" && value == "attribute";
        Assert.Equal(isTagOfAttribute ? !allowMatchesProperty : allowMatchesProperty, isAllowedByAllow);
        Assert.Equal(isTagOfAttribute ? denyMatchesProperty : !denyMatchesProperty, isAllowedByDeny);
        Assert.Equal(otherAllow.CanWrite(member), isAllowedByAllow);
        Assert.Equal(otherDeny.CanWrite(member), isAllowedByDeny);
        Assert.Equal(membersBefore.AsEnumerable(), parent.Properties.AsEnumerable());
    }

    [Fact]
    public void WhenTheDescribedMembersSubjectHasNoListablePath_ThenALocationIndependentPatternDecidesBySegment()
    {
        // Arrange
        var (parent, root) = CreateParent(SubjectState.Detached, addMembers: false);
        var (allowNote, denyNote) = CompileAllowAndDeny("paths", "**/" + PropertyName, SubjectState.Detached, root);
        var (allowOther, denyOther) = CompileAllowAndDeny("paths", "**/Other", SubjectState.Detached, root);
        var description = new MemberDescription(parent, PropertyTags, PropertyName);

        // Act
        var isAllowedByAllowNote = allowNote.IsAllowed(description, PermissionAction.Write);
        var isAllowedByDenyNote = denyNote.IsAllowed(description, PermissionAction.Write);
        var isAllowedByAllowOther = allowOther.IsAllowed(description, PermissionAction.Write);
        var isAllowedByDenyOther = denyOther.IsAllowed(description, PermissionAction.Write);

        // Assert
        Assert.True(isAllowedByAllowNote);
        Assert.False(isAllowedByDenyNote);
        Assert.False(isAllowedByAllowOther);
        Assert.True(isAllowedByDenyOther);
    }

    [Fact]
    public void WhenAMemberIsDescribed_ThenTheTagProviderIsNotAsked()
    {
        // Arrange
        var (parent, _) = CreateParent(SubjectState.OnePath, addMembers: false);
        var askedMembers = new List<RegisteredSubjectProperty>();
        var tagProvider = new DelegateTagProvider(member =>
        {
            askedMembers.Add(member);
            return [];
        }, DeclaredTags);
        var policy = Compile([Role("Writer", allow: [Rule(Write, tags: ["note"])])], ["Writer"], systemDeny: [], tagProvider);

        // Act
        var isAllowed = policy.IsAllowed(new MemberDescription(parent, PropertyTags, PropertyName), PermissionAction.Write);

        // Assert
        Assert.True(isAllowed);
        Assert.Empty(askedMembers);
    }

    [Fact]
    public void WhenAMemberIsDescribed_ThenTheCheckAllocatesNothing()
    {
        // Arrange
        var (parent, root) = CreateParent(SubjectState.OnePath, addMembers: false);
        var policy = Compile(
            [Role("Writer", allow: [Rule(Write, tags: ["note"])], deny: [Rule(Write, paths: ["Rooms/**"]), Rule(Write, paths: ["**/Other"])])],
            ["Writer"], systemDeny: [], Tags, root: root);
        var isAllowed = IsAllowed(policy, parent);

        // Act
        var allocated = AllocationTestHelpers.MeasureAllocatedBytes(() =>
        {
            for (var i = 0; i < 100; i++)
            {
                isAllowed &= IsAllowed(policy, parent);
            }
        });

        // Assert
        Assert.True(isAllowed);
        Assert.Equal(0, allocated);
    }

    [Fact]
    public void WhenTheActionIsUnknown_ThenItIsHandledAsForAMember()
    {
        // Arrange
        var (parent, _) = CreateParent(SubjectState.OnePath, addMembers: false);
        var policy = Compile(Role("Writer", allow: [Rule(Write)]));
        var unknown = new PermissionAction("unknown");

        // Act
        var isAllowedByDenyAll = AuthorizationPolicy.DenyAll.IsAllowed(new MemberDescription(parent, [], PropertyName), unknown);

        // Assert
        Assert.False(isAllowedByDenyAll);
        Assert.Throws<ArgumentException>(
            () => policy.IsAllowed(new MemberDescription(parent, [], PropertyName), unknown));
    }

    [Fact]
    public void WhenTheDescriptionIsIncomplete_ThenItThrows()
    {
        // Arrange
        var (parent, _) = CreateParent(SubjectState.OnePath, addMembers: false);

        // Act & Assert
        Assert.Throws<ArgumentNullException>(() => new MemberDescription(null!, [], PropertyName));
        Assert.Throws<ArgumentException>(() => new MemberDescription(parent, default, PropertyName));
        Assert.Throws<ArgumentException>(() => new MemberDescription(parent, ["note", null!], PropertyName));
        Assert.Throws<ArgumentException>(() => new MemberDescription(parent, [], string.Empty));
        Assert.Throws<ArgumentException>(() => AuthorizationPolicy.DenyAll.IsAllowed(default(MemberDescription), PermissionAction.Write));
    }

    private static bool IsAllowed(AuthorizationPolicy policy, RegisteredSubject parent)
        => policy.IsAllowed(new MemberDescription(parent, PropertyTags, PropertyName), PermissionAction.Write);

    private static (AuthorizationPolicy Allow, AuthorizationPolicy Deny) CompileAllowAndDeny(
        string selector, string value, SubjectState state, IInterceptorSubject root)
    {
        string[] values = [value];
        var rule = selector switch
        {
            "tags" => Rule(Write, tags: values),
            "types" => Rule(Write, types: values),
            _ => Rule(Write, paths: values)
        };
        var excludedProperty = state == SubjectState.PathThroughAnExcludedProperty ? nameof(Home.Spare) : string.Empty;
        var definition = AuthorizationDefinition.Create(
            [Role("Allow", allow: [rule]), Role("Deny", allow: [Rule(Write)], deny: [rule])], [],
            KnownActions, new ExcludingPathProvider(excludedProperty, '/'), root, Tags);
        return (definition.Compile(["Allow"]), definition.Compile(["Deny"]));
    }

    // Two graphs of the same state have the same paths, so the described member of one is compared with the real one of the other.
    private static (RegisteredSubject Parent, IInterceptorSubject Root) CreateParent(SubjectState state, bool addMembers)
    {
        var light = state is SubjectState.Root ? new Light(CreateContext()) : new Light();
        var home = Create();
        switch (state)
        {
            case SubjectState.Root:
                break;
            case SubjectState.SeveralPaths:
                home.Rooms["Kitchen"].Lights = new Dictionary<string, Light> { ["New"] = light };
                home.Spare = light;
                break;
            case SubjectState.TooManyPaths:
                home.Areas = Enumerable.Range(0, 65).ToDictionary(index => $"Area{index}", _ => new Room());
                home.Rooms["Kitchen"].Lights = new Dictionary<string, Light> { ["New"] = light };
                foreach (var area in home.Areas.Values)
                {
                    area.Lights = new Dictionary<string, Light> { ["New"] = light };
                }

                break;
            default:
                home.Spare = light;
                break;
        }

        var registered = Registered(light);
        if (addMembers)
        {
            registered.AddProperty(PropertyName, typeof(string), _ => null, null);
            registered.TryGetProperty(AttributedProperty)!.AddAttribute(PropertyName, typeof(string), _ => null, null);
        }

        if (state == SubjectState.Detached)
        {
            home.Spare = null;
        }

        return (registered, state == SubjectState.Root ? light : home);
    }

    private static ImmutableArray<string> GetTags(RegisteredSubjectProperty member)
    {
        if (member.BrowseName != PropertyName)
        {
            return [];
        }

        return member.IsAttribute ? AttributeTags : PropertyTags;
    }
}
