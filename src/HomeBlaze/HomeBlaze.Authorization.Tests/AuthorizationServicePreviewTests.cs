using HomeBlaze.Authorization.Tests.Subjects;
using Namotion.Interceptor;
using Namotion.Interceptor.Authorization;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using Xunit;

namespace HomeBlaze.Authorization.Tests;

public sealed class AuthorizationServicePreviewTests : IDisposable
{
    private readonly IInterceptorSubjectContext _context;
    private readonly AuthorizationService _service;
    private readonly TestRoot _root;
    private readonly RegisteredSubject _subject;

    public AuthorizationServicePreviewTests()
    {
        _context = TestContext.Create();
        _service = new AuthorizationService(_context, () => _root);
        _root = new TestRoot(_context);
        _subject = new TagTestSubject(_context).TryGetRegisteredSubject()!;
    }

    public void Dispose() => _service.Dispose();

    [Fact]
    public void WhenTheEditedRoleAllowsAMemberItsSavedVersionDoesNot_ThenThePreviewAllowsIt()
    {
        // Arrange
        AddAuthorization(("custom", new Role()));

        // Act
        var result = _service.PreviewPolicy(new AuthorizationRole { Name = "custom", Allow = [ReadPlain()] }, PrincipalKind.NonHuman);

        // Assert
        Assert.Null(result.Error);
        Assert.True(result.Policy.CanRead(Member(nameof(TagTestSubject.Plain))));
        Assert.False(result.Policy.CanRead(Member(nameof(TagTestSubject.Temperature))));
    }

    [Fact]
    public void WhenTheEditedRoleIsNotSaved_ThenThePreviewCompilesItWithTheSavedRoles()
    {
        // Arrange
        AddAuthorization(("saved", new Role { Allow = [ReadPlain()] }));

        // Act
        var result = _service.PreviewPolicy(new AuthorizationRole { Name = "new", Includes = ["saved", BuiltInRoles.ReaderName] }, PrincipalKind.NonHuman);

        // Assert
        Assert.Null(result.Error);
        Assert.True(result.Policy.CanRead(Member(nameof(TagTestSubject.Plain))));
        Assert.True(result.Policy.CanRead(Member(nameof(TagTestSubject.Temperature))));
    }

    [Fact]
    public void WhenTheEditedRoleHasTheNameOfASavedRole_ThenItReplacesTheSavedRole()
    {
        // Arrange
        AddAuthorization(("custom", new Role { Allow = [ReadPlain()] }));

        // Act
        var result = _service.PreviewPolicy(new AuthorizationRole { Name = "custom" }, PrincipalKind.NonHuman);

        // Assert
        Assert.Null(result.Error);
        Assert.False(result.Policy.CanRead(Member(nameof(TagTestSubject.Plain))));
    }

    [Fact]
    public void WhenTheEditedRoleAllowsWhatASystemRuleDenies_ThenThePreviewDeniesIt()
    {
        // Arrange
        var allowEverything = new PermissionRule { Actions = AuthorizationActions.All };

        // Act
        var result = _service.PreviewPolicy(new AuthorizationRole { Name = "custom", Allow = [allowEverything] }, PrincipalKind.NonHuman);

        // Assert
        Assert.Null(result.Error);
        Assert.True(result.Policy.CanRead(Member(nameof(TagTestSubject.Plain))));
        Assert.False(result.Policy.CanRead(Member(nameof(TagTestSubject.Password))));
    }

    [Fact]
    public void WhenTheEditedRoleCompletesAnIncludeCycle_ThenThePreviewReturnsTheError()
    {
        // Arrange
        AddAuthorization(("custom", new Role()), ("other", new Role { Includes = ["custom"] }));

        // Act
        var result = _service.PreviewPolicy(new AuthorizationRole { Name = "custom", Includes = ["other"] }, PrincipalKind.NonHuman);

        // Assert
        Assert.Same(AuthorizationPolicy.DenyAll, result.Policy);
        Assert.Contains("includes itself", result.Error);
    }

    [Fact]
    public void WhenTheEditedRoleIncludesAnUnknownRole_ThenThePreviewReturnsTheError()
    {
        // Act
        var result = _service.PreviewPolicy(new AuthorizationRole { Name = "custom", Includes = ["missing"] }, PrincipalKind.NonHuman);

        // Assert
        Assert.Same(AuthorizationPolicy.DenyAll, result.Policy);
        Assert.Contains("'missing'", result.Error);
    }

    [Fact]
    public void WhenTheEditedRoleDeniesAnUnknownTag_ThenThePreviewDeniesAllWithTheError()
    {
        // Arrange
        var deny = new PermissionRule { Tags = ["operations"], Actions = [AuthorizationActions.Execute] };

        // Act
        var result = _service.PreviewPolicy(new AuthorizationRole { Name = "custom", Includes = [BuiltInRoles.OperatorName], Deny = [deny] }, PrincipalKind.NonHuman);

        // Assert
        Assert.Same(AuthorizationPolicy.DenyAll, result.Policy);
        Assert.Contains("Tag 'operations' of role 'custom' is unknown", result.Error);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData(BuiltInRoles.ReaderName)]
    [InlineData(BuiltInRoles.OperatorName)]
    [InlineData("Custom")]
    [InlineData("System")]
    public void WhenTheEditedRoleHasAnUnusableName_ThenThePreviewReturnsTheReason(string name)
    {
        // Act
        var result = _service.PreviewPolicy(new AuthorizationRole { Name = name, Allow = [ReadPlain()] }, PrincipalKind.NonHuman);

        // Assert
        Assert.Same(AuthorizationPolicy.DenyAll, result.Policy);
        Assert.NotNull(result.Error);
    }

    [Fact]
    public void WhenTheEditedRoleHasAPathPatternWithALeadingSeparator_ThenThePreviewReturnsTheError()
    {
        // Act
        var result = _service.PreviewPolicy(new AuthorizationRole { Name = "custom", Allow = [ReadHome()] }, PrincipalKind.NonHuman);

        // Assert
        Assert.Same(AuthorizationPolicy.DenyAll, result.Policy);
        Assert.Equal("Path pattern '/Home/**' of role 'custom' starts with the path separator '/'; patterns start at the root, so remove the leading separator.", result.Error);
    }

    [Fact]
    public async Task WhenAPreviewIsCompiled_ThenThePoliciesAndStatusesOfTheSavedRolesDoNotChange()
    {
        // Arrange
        var good = new Role { Allow = [ReadPlain()] };
        var bad = new Role { Allow = [new PermissionRule { Paths = ["/Home"], Actions = [PermissionAction.Read] }] };
        AddAuthorization(("good", good), ("bad", bad));
        var goodBefore = _service.GetPolicy(["good"]);
        await StatusAssert.NotNullAsync(() => bad.Status);
        var badStatusBefore = bad.Status;

        // Act
        var badPreview = _service.PreviewPolicy(new AuthorizationRole { Name = "good", Includes = ["missing"] }, PrincipalKind.NonHuman);
        var fixedPreview = _service.PreviewPolicy(new AuthorizationRole { Name = "bad", Allow = [ReadPlain()] }, PrincipalKind.NonHuman);

        // Assert
        Assert.NotNull(badPreview.Error);
        Assert.Null(fixedPreview.Error);
        Assert.Same(goodBefore.Policy, _service.GetPolicy(["good"]).Policy);

        // Read right away rather than awaited: the statuses were final before the previews, so a change would show here.
        Assert.Null(good.Status);
        Assert.Equal(badStatusBefore, bad.Status);
        Assert.NotNull(_service.GetPolicy(["bad"]).Error);
    }

    [Theory]
    [InlineData("Devices/**")]
    [InlineData("Devices/Motor")]
    [InlineData("**/Motor")]
    public void WhenAPathPatternIsValid_ThenValidationReturnsNoError(string pattern)
    {
        // Act
        var error = _service.ValidatePathPattern(pattern);

        // Assert
        Assert.Null(error);
    }

    [Theory]
    [InlineData("", "A rule has the path '', which is empty")]
    [InlineData("/Devices", "Path pattern '/Devices' starts with the path separator '/'; patterns start at the root, so remove the leading separator.")]
    [InlineData("/", "Path pattern '/' starts with the path separator '/'; patterns start at the root, so remove the leading separator.")]
    [InlineData("Devices/ a", "Path pattern 'Devices/ a' has a segment with leading or trailing whitespace.")]
    [InlineData("Devices[", "Path pattern 'Devices[' is malformed: ")]
    [InlineData("Line/Machines[CNC1]", "Path pattern 'Line/Machines[CNC1]' matches no member; use 'Line/Machines[CNC1]/**' for the subject and everything below it, or 'Line/Machines[CNC1]/*' for its members.")]
    [InlineData("a//b", "Path pattern 'a//b' has an empty segment; '/' may only separate segments.")]
    [InlineData("Devices/", "Path pattern 'Devices/' has an empty segment; '/' may only separate segments.")]
    public void WhenAPathPatternIsInvalid_ThenValidationReturnsTheErrorWithoutNamingARole(string pattern, string expectedStart)
    {
        // Act
        var error = _service.ValidatePathPattern(pattern);

        // Assert
        Assert.NotNull(error);
        Assert.StartsWith(expectedStart, error);
        Assert.DoesNotContain("role", error, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("HomeBlaze.Abstractions.Devices.Light.ILightbulb")]
    [InlineData("HomeBlaze.Authorization.Tests.Outer+Nested")]
    public void WhenATypeNameIsValid_ThenValidationReturnsNoError(string typeName)
    {
        // Act
        var error = _service.ValidateTypeName(typeName);

        // Assert
        Assert.Null(error);
    }

    [Theory]
    [InlineData("ILight", "A rule has the type 'ILight', which is not a full type name; ")]
    [InlineData("HomeBlaze.*", "A rule has the type 'HomeBlaze.*', which is not a full type name; ")]
    [InlineData("System.Collections.Generic.List`1", "A rule has the type 'System.Collections.Generic.List`1', which is not a full type name; ")]
    public void WhenATypeNameIsInvalid_ThenValidationReturnsTheCompileErrorWithoutNamingARole(string typeName, string expectedStart)
    {
        // Act
        var error = _service.ValidateTypeName(typeName);

        // Assert
        Assert.NotNull(error);
        Assert.StartsWith(expectedStart, error);
        Assert.DoesNotContain("role", error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void WhenATypeNameIsValidatedAgain_ThenTheCachedErrorIsReturned()
    {
        // Arrange
        var first = _service.ValidateTypeName("ILight");

        // Act
        var second = _service.ValidateTypeName("ILight");

        // Assert
        Assert.NotNull(first);
        Assert.Same(first, second);
    }

    [Fact]
    public void WhenAPathPatternIsValidatedAgain_ThenTheCachedErrorIsReturned()
    {
        // Arrange
        var first = _service.ValidatePathPattern("/Devices");

        // Act
        var second = _service.ValidatePathPattern("/Devices");

        // Assert
        Assert.NotNull(first);
        Assert.Same(first, second);
    }

    [Fact]
    public void WhenAPathPatternNamesAnEntry_ThenItsWarningSaysSoAsTheRoleWarningDoes()
    {
        // Arrange
        _root.Children = new Dictionary<string, IInterceptorSubject> { ["Kitchen"] = new TagTestSubject() };

        // Act
        var warning = _service.GetPathPatternWarning("Kitchen");

        // Assert
        Assert.Equal(
            "Path pattern 'Kitchen' names a subject, not a member, and matches nothing; use 'Kitchen/**' for the subject and everything below it, or 'Kitchen/*' for its members.",
            warning);
    }

    [Theory]
    [InlineData("Kitchen/**")]
    [InlineData("Kitchen*")]
    [InlineData("Kitchen/Plain")]
    [InlineData("Missing")]
    [InlineData("/Kitchen")]
    public void WhenAPathPatternHasAWildcardIsInvalidOrNamesNoEntry_ThenItHasNoWarning(string pattern)
    {
        // Arrange
        _root.Children = new Dictionary<string, IInterceptorSubject> { ["Kitchen"] = new TagTestSubject() };

        // Act
        var warning = _service.GetPathPatternWarning(pattern);

        // Assert
        Assert.Null(warning);
    }

    [Fact]
    public void WhenAnEntryIsAddedAfterAPatternWasChecked_ThenTheNextCheckWarns()
    {
        // Arrange
        const string pattern = "Kitchen";
        var before = _service.GetPathPatternWarning(pattern);

        // Act
        _root.Children = new Dictionary<string, IInterceptorSubject> { ["Kitchen"] = new TagTestSubject() };
        var after = _service.GetPathPatternWarning(pattern);

        // Assert
        Assert.Null(before);
        Assert.NotNull(after);
    }

    [Fact]
    public void WhenTheRolesChangeBetweenPreviewsOfTheSameRole_ThenItIsCompiledWithTheChangedRoles()
    {
        // Arrange
        var saved = new Role();
        AddAuthorization(("saved", saved));
        var role = new AuthorizationRole { Name = "new", Includes = ["saved"] };
        Assert.False(_service.PreviewPolicy(role, PrincipalKind.NonHuman).Policy.CanRead(Member(nameof(TagTestSubject.Plain))));

        // Act
        saved.Allow = [ReadPlain()];
        var result = _service.PreviewPolicy(role, PrincipalKind.NonHuman);

        // Assert
        Assert.True(result.Policy.CanRead(Member(nameof(TagTestSubject.Plain))));
    }

    [Fact]
    public void WhenTheRootIsNotLoaded_ThenPatternsAreValidatedButHaveNoWarningAndThePreviewDeniesAll()
    {
        // Arrange
        var context = TestContext.Create();
        var holder = new TestRoot(context) { Children = new Dictionary<string, IInterceptorSubject> { ["Kitchen"] = new TagTestSubject() } };
        using var service = new AuthorizationService(context, () => null);

        // Act
        var validError = service.ValidatePathPattern("Kitchen");
        var invalidError = service.ValidatePathPattern("/Kitchen");
        var warning = service.GetPathPatternWarning("Kitchen");
        var preview = service.PreviewPolicy(new AuthorizationRole { Name = "custom", Allow = [ReadPlain()] }, PrincipalKind.NonHuman);

        // Assert
        Assert.Null(validError);
        Assert.Equal("Path pattern '/Kitchen' starts with the path separator '/'; patterns start at the root, so remove the leading separator.", invalidError);
        Assert.Null(warning);
        Assert.Same(AuthorizationPolicy.DenyAll, preview.Policy);
        Assert.Equal(AuthorizationService.GraphNotLoadedError, preview.Error);
        GC.KeepAlive(holder);
    }

    private void AddAuthorization(params (string Name, Role Role)[] roles)
    {
        var authorization = new Authorization
        {
            Roles = roles.ToDictionary(entry => entry.Name, entry => entry.Role)
        };
        _root.Children = new Dictionary<string, IInterceptorSubject> { ["Authorization"] = authorization };
    }

    private RegisteredSubjectProperty Member(string name) => _subject.TryGetProperty(name)!;

    private static PermissionRule ReadHome() =>
        new() { Paths = ["/Home/**"], Actions = [PermissionAction.Read] };

    private static PermissionRule ReadPlain() =>
        new() { Paths = [$"**/{nameof(TagTestSubject.Plain)}"], Actions = [PermissionAction.Read] };
}
