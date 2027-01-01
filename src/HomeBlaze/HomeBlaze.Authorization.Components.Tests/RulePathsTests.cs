using Namotion.Interceptor;
using Namotion.Interceptor.Authorization;
using Namotion.Interceptor.Registry;
using Xunit;

namespace HomeBlaze.Authorization.Components.Tests;

public sealed class RulePathsTests : IDisposable
{
    private readonly TestAuthorizationGraph _graph = TestAuthorizationGraph.Create("kitchen");

    public void Dispose() => _graph.Dispose();

    [Theory]
    [InlineData("/Devices", "Devices/**")] // a subject in a folder
    [InlineData("/", "**")] // the root
    [InlineData("/Devices/Child", "Devices/Child/**")] // a property holding a subject
    [InlineData("/Devices/Temperature", "Devices/Temperature")] // a value
    [InlineData("/Devices/Child/Password", "Devices/Child/Password")] // a value below a reference
    [InlineData("/Devices/Start", "Devices/Start")] // a method
    [InlineData("/Devices/Temperature_Minimum", "Devices/Temperature@Minimum")] // an attribute, as the path provider spells it
    [InlineData("/Nowhere", "Nowhere")] // nothing
    public void WhenAPathIsPicked_ThenTheSubjectsAndWhatHoldsThemGetTheBranchAndOtherMembersTheirPath(string path, string expectedPattern)
    {
        // Act
        var pattern = RulePaths.GetPickedPattern(path, _graph.PathResolver, _graph.Service.PathProvider);

        // Assert
        Assert.Equal(expectedPattern, pattern);
    }

    [Fact]
    public void WhenTheFirstParentIsOutsideTheRoot_ThenThePickedPatternAndTheMemberPathStartAtTheRoot()
    {
        // Arrange
        var context = ((IInterceptorSubject)_graph.Root).Context;
        var lamp = new TestDevice();
        _ = new TestDevice(context) { Child = lamp };
        _graph.Root.Children = new Dictionary<string, IInterceptorSubject>(_graph.Root.Children) { ["Lamp"] = lamp };
        var temperature = lamp.TryGetRegisteredSubject()!.TryGetProperty(nameof(TestDevice.Temperature))!;

        // Act
        var pattern = RulePaths.GetPickedPattern("/Lamp", _graph.PathResolver, _graph.Service.PathProvider);
        var memberPath = RulePaths.GetMemberPath(temperature, _graph.Service.PathProvider, _graph.Root);

        // Assert
        Assert.Equal("Lamp/**", pattern);
        Assert.Equal("Lamp/Temperature", memberPath);
    }

    [Fact]
    public void WhenTheFirstParentIsBelowTheSubjectItself_ThenThePathsDoNotPassTheSubject()
    {
        // Arrange
        var lamp = new TestDevice(((IInterceptorSubject)_graph.Root).Context) { Child = new TestDevice() };
        lamp.Child.Child = lamp;
        _graph.Root.Children = new Dictionary<string, IInterceptorSubject>(_graph.Root.Children) { ["Lamp"] = lamp };
        var temperature = lamp.TryGetRegisteredSubject()!.TryGetProperty(nameof(TestDevice.Temperature))!;

        // Act
        var pattern = RulePaths.GetPickedPattern("/Lamp", _graph.PathResolver, _graph.Service.PathProvider);
        var memberPath = RulePaths.GetMemberPath(temperature, _graph.Service.PathProvider, _graph.Root);

        // Assert
        Assert.Equal("Lamp/**", pattern);
        Assert.Equal("Lamp/Temperature", memberPath);
    }

    [Theory]
    [InlineData("**", true)]
    [InlineData("**/*", true)]
    [InlineData("**/**", true)]
    [InlineData("**/**/*", true)]
    [InlineData("**/***", true)]
    [InlineData("*", false)] // only the members of the root
    [InlineData("***", false)] // only the members of the root
    [InlineData("**/TurnOn", false)]
    [InlineData("Devices/**", false)]
    [InlineData("*/**", false)]
    public void WhenAPatternIsChecked_ThenOnlyAnySegmentsOptionallyFollowedByStarsMatchEveryMember(string pattern, bool expected)
    {
        // Act
        var matchesEveryMember = RulePaths.MatchesEveryMember(pattern, _graph.Service.PathProvider);

        // Assert
        Assert.Equal(expected, matchesEveryMember);
    }

    [Fact]
    public void WhenTheMembersOfASubjectGetTheirPaths_ThenARuleWithEachPathMatchesThatMember()
    {
        // Arrange
        var members = _graph.Devices.Child!.TryGetRegisteredSubject()!.Properties;

        // Act
        var paths = members.Select(member => RulePaths.GetMemberPath(member, _graph.Service.PathProvider, _graph.Root)).ToList();

        // Assert
        for (var index = 0; index < members.Length; index++)
        {
            var role = new AuthorizationRole
            {
                Name = "kitchen",
                Allow = [new PermissionRule { Paths = [paths[index]!], Actions = [PermissionAction.Read] }]
            };
            var policy = _graph.Service.PreviewPolicy(role, PrincipalKind.NonHuman).Policy;
            var decision = policy.Explain(members[index], PermissionAction.Read);
            // A path matches a secret too, but does not cover it, as secret is an opt-in tag.
            Assert.True(
                decision.AllowedByRule is not null || decision.UncoveredOptInTag is not null,
                $"'{paths[index]}' does not match {members[index].Name}.");
        }

        Assert.Contains("Devices/Child/Temperature", paths);
        Assert.Contains("Devices/Child/Start", paths);
    }
}
