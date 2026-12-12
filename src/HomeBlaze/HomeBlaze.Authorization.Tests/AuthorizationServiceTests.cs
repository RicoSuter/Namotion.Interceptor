using System.Reactive.Concurrency;
using System.Runtime.CompilerServices;
using HomeBlaze.Authorization.Internal;
using HomeBlaze.Authorization.Tests.Subjects;
using Namotion.Interceptor;
using Namotion.Interceptor.Authorization;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Testing;
using Namotion.Interceptor.Tracking;
using Xunit;

namespace HomeBlaze.Authorization.Tests;

public sealed class AuthorizationServiceTests : IDisposable
{
    private const string PlainPattern = "**/" + nameof(TagTestSubject.Plain);

    private readonly IInterceptorSubjectContext _context;
    private readonly AuthorizationService _service;
    private readonly TestRoot _root;
    private readonly RegisteredSubject _subject;

    public AuthorizationServiceTests()
    {
        _context = TestContext.Create();
        _root = new TestRoot(_context);
        _service = new AuthorizationService(_context, () => _root);
        _subject = new TagTestSubject(_context).TryGetRegisteredSubject()!;
    }

    public void Dispose() => _service.Dispose();

    [Fact]
    public void WhenOnlyBuiltInRolesAreNamed_ThenThePolicyCompilesWithoutAnAuthorization()
    {
        // Act
        var result = _service.GetPolicy([BuiltInRoles.ReaderName]);

        // Assert
        Assert.Null(result.Error);
        Assert.NotSame(AuthorizationPolicy.DenyAll, result.Policy);
        Assert.True(result.Policy.CanRead(Member(nameof(TagTestSubject.Temperature))));
        Assert.False(result.Policy.CanWrite(Member(nameof(TagTestSubject.Temperature))));
    }

    [Fact]
    public void WhenEveryPrincipalsRolesCompileWithTheCandidateRoles_ThenValidationPasses()
    {
        // Arrange
        var family = new AuthorizationRole { Name = "family", Includes = [BuiltInRoles.ReaderName] };

        // Act
        var error = _service.ValidateRoles([family], [family], [new("Agent", ["family"]), new("Empty", []), new("operator", [BuiltInRoles.OperatorName])]);

        // Assert
        Assert.Null(error);
    }

    [Fact]
    public void WhenAPrincipalWouldNameARoleTheCandidateLacks_ThenValidationNamesThePrincipalAndTheRole()
    {
        // Arrange
        var family = new AuthorizationRole { Name = "family", Includes = [BuiltInRoles.ReaderName] };
        var gone = new AuthorizationRole { Name = "gone" };

        // Act
        var includeError = _service.ValidateRoles([family], [family with { Includes = ["missing"] }], [new("kitchen helper", ["family"])]);
        var missingError = _service.ValidateRoles([gone], [], [new("alice", [BuiltInRoles.ReaderName, "gone"]), new("bob", ["gone"])]);

        // Assert
        Assert.Contains("missing", includeError);
        Assert.Contains("kitchen helper", includeError);
        Assert.Contains("gone", missingError);
        Assert.Contains("alice, bob", missingError);
    }

    [Fact]
    public void WhenAPrincipalsRolesFailAlready_ThenTheyDoNotBlockTheChange()
    {
        // Arrange
        var gone = new AuthorizationRole { Name = "gone" };

        // Act
        var unrelatedError = _service.ValidateRoles([], [new AuthorizationRole { Name = "family" }], [new("Agent", ["gone"])]);
        var repairError = _service.ValidateRoles([], [gone], [new("Agent", ["gone"])]);

        // Assert
        Assert.Null(unrelatedError);
        Assert.Null(repairError);
    }

    [Fact]
    public void WhenARoleIsRenamed_ThenThePrincipalsAreValidatedWithTheNewName()
    {
        // Arrange
        var family = new AuthorizationRole { Name = "family" };
        var household = new AuthorizationRole { Name = "household" };

        // Act
        var renameError = _service.ValidateRoles([family], [household], [new("Agent", ["family"])], "family", "household");
        var plainError = _service.ValidateRoles([family], [household], [new("Agent", ["family"])]);

        // Assert
        Assert.Null(renameError);
        Assert.NotNull(plainError);
    }

    [Fact]
    public void WhenACustomRoleAllowsAMember_ThenThePolicyAllowsIt()
    {
        // Arrange
        AddAuthorization(("plainreader", new Role { Allow = [ReadPlain()] }));

        // Act
        var result = _service.GetPolicy(["plainreader"]);

        // Assert
        Assert.Null(result.Error);
        Assert.True(result.Policy.CanRead(Member(nameof(TagTestSubject.Plain))));
        Assert.False(result.Policy.CanRead(Member(nameof(TagTestSubject.Temperature))));
    }

    [Fact]
    public void WhenACustomRoleIncludesABuiltInRole_ThenThePolicyAllowsBoth()
    {
        // Arrange
        AddAuthorization(("plainreader", new Role { Includes = [BuiltInRoles.ReaderName], Allow = [ReadPlain()] }));

        // Act
        var result = _service.GetPolicy(["plainreader"]);

        // Assert
        Assert.Null(result.Error);
        Assert.True(result.Policy.CanRead(Member(nameof(TagTestSubject.Plain))));
        Assert.True(result.Policy.CanRead(Member(nameof(TagTestSubject.Temperature))));
    }

    [Fact]
    public void WhenANameIsUnknown_ThenThePolicyDeniesAllAndTheErrorNamesIt()
    {
        // Act
        var result = _service.GetPolicy([BuiltInRoles.ReaderName, "missing"]);

        // Assert
        Assert.Same(AuthorizationPolicy.DenyAll, result.Policy);
        Assert.Contains("'missing'", result.Error);
    }

    [Fact]
    public void WhenNoRolesAreNamed_ThenThePolicyDeniesAllAndTheErrorSaysSo()
    {
        // Act
        var result = _service.GetPolicy([]);

        // Assert
        Assert.Same(AuthorizationPolicy.DenyAll, result.Policy);
        Assert.Equal("No roles are assigned.", result.Error);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void WhenARoleNameIsEmpty_ThenThePolicyDeniesAllAndTheErrorSaysSo(string? name)
    {
        // Act
        var result = _service.GetPolicy([BuiltInRoles.ReaderName, name!]);

        // Assert
        Assert.Same(AuthorizationPolicy.DenyAll, result.Policy);
        Assert.Equal("A role name is empty.", result.Error);
    }

    [Fact]
    public async Task WhenARoleHasABadPattern_ThenPrincipalsNamingItAreDeniedAndItsStatusIsSetWhileOtherRolesWork()
    {
        // Arrange
        var bad = new Role { Allow = [new PermissionRule { Paths = ["/Home"], Actions = [PermissionAction.Read] }] };
        var good = WithUnsetStatuses(new Role { Allow = [ReadPlain()] });
        AddAuthorization(("bad", bad), ("good", good));

        // Act
        var badResult = _service.GetPolicy(["good", "bad"]);
        var goodResult = _service.GetPolicy(["good"]);

        // Assert
        Assert.Same(AuthorizationPolicy.DenyAll, badResult.Policy);
        Assert.Contains("'bad'", badResult.Error);
        await StatusAssert.ContainsAsync("'bad'", () => bad.Status);
        Assert.Null(goodResult.Error);
        Assert.True(goodResult.Policy.CanRead(Member(nameof(TagTestSubject.Plain))));
        await StatusAssert.EqualAsync(null, () => good.Status);
    }

    [Fact]
    public async Task WhenAPatternStartsWithTheSeparator_ThenTheRoleIsDeniedAndItsStatusSaysToRemoveIt()
    {
        // Arrange
        const string pattern = "/Home/**";
        var role = new Role { Deny = [new PermissionRule { Paths = ["Home/**", pattern], Actions = [PermissionAction.Read] }] };
        AddAuthorization(("custom", role));

        // Act
        var result = _service.GetPolicy(["custom"]);

        // Assert
        var expected = $"Path pattern '{pattern}' of role 'custom' starts with the path separator '/'; patterns start at the root, so remove the leading separator.";
        Assert.Same(AuthorizationPolicy.DenyAll, result.Policy);
        Assert.Equal(expected, result.Error);
        await StatusAssert.EqualAsync(expected, () => role.Status);
    }

    [Fact]
    public async Task WhenAnIncludedRoleHasAPatternThatStartsWithTheSeparator_ThenPrincipalsOfTheIncludingRoleAreDenied()
    {
        // Arrange
        var included = new Role { Allow = [new PermissionRule { Paths = ["/Home/**"], Actions = [PermissionAction.Read] }] };
        var including = new Role { Includes = ["included"], Allow = [ReadPlain()] };
        AddAuthorization(("included", included), ("including", including));

        // Act
        var result = _service.GetPolicy(["including"]);

        // Assert
        Assert.Same(AuthorizationPolicy.DenyAll, result.Policy);
        Assert.Equal("Path pattern '/Home/**' of role 'included' starts with the path separator '/'; patterns start at the root, so remove the leading separator.", result.Error);
        await StatusAssert.EqualAsync(result.Error, () => including.Status);
    }

    [Theory]
    [InlineData("operations")]
    [InlineData("requires_confirmation")]
    public async Task WhenADenyNamesAnUnknownTag_ThenTheRoleAndPrincipalsIncludingItAreDenied(string tag)
    {
        // Arrange
        var role = new Role
        {
            Includes = [BuiltInRoles.OperatorName],
            Deny = [new PermissionRule { Tags = [tag], Actions = [AuthorizationActions.Execute] }]
        };
        var including = new Role { Includes = ["custom"] };
        AddAuthorization(("custom", role), ("including", including));

        // Act
        var result = _service.GetPolicy(["custom"]);
        var includingResult = _service.GetPolicy(["including"]);

        // Assert
        var expected = $"Tag '{tag}' of role 'custom' is unknown; the tags are state, configuration, secret, query, operation, requires-confirmation, subjects, attribute, metadata, requires-user-interface, administration.";
        Assert.Same(AuthorizationPolicy.DenyAll, result.Policy);
        Assert.Equal(expected, result.Error);
        Assert.Same(AuthorizationPolicy.DenyAll, includingResult.Policy);
        Assert.Equal(expected, includingResult.Error);
        await StatusAssert.EqualAsync(expected, () => role.Status);
    }

    [Fact]
    public void WhenARuleNamesAKnownTagInAnotherCase_ThenTheRoleCompiles()
    {
        // Arrange
        var role = new Role { Deny = [new PermissionRule { Tags = ["Operation"], Actions = [AuthorizationActions.Execute] }] };
        AddAuthorization(("custom", role));

        // Act
        var result = _service.GetPolicy(["custom"]);

        // Assert
        Assert.Null(result.Error);
    }

    [Fact]
    public async Task WhenACustomRoleHasABuiltInName_ThenItIsNotUsedAndItsStatusSaysTheNameIsReserved()
    {
        // Arrange
        var reserved = new Role { Allow = [new PermissionRule { Paths = [PlainPattern], Actions = [PermissionAction.Write] }] };
        AddAuthorization(("reader", reserved));

        // Act
        var result = _service.GetPolicy([BuiltInRoles.ReaderName]);

        // Assert
        Assert.Null(result.Error);
        Assert.False(result.Policy.CanWrite(Member(nameof(TagTestSubject.Plain))));
        await StatusAssert.EqualAsync("The name 'reader' is reserved for a built-in role.", () => reserved.Status);
        Assert.Equal([BuiltInRoles.ReaderName, BuiltInRoles.OperatorName, BuiltInRoles.AgentName, BuiltInRoles.EverythingName], _service.GetRoleNames());
    }

    [Theory]
    [InlineData(PrincipalKind.NonHuman)]
    [InlineData(PrincipalKind.Person)]
    [InlineData(PrincipalKind.Anonymous)]
    public async Task WhenACustomRoleIsNamedSystem_ThenItIsUsedAndTheSystemRulesStillDeny(PrincipalKind kind)
    {
        // Arrange
        var system = WithUnsetStatuses(new Role { Includes = [BuiltInRoles.EverythingName] });
        AddAuthorization(("system", system));

        // Act
        var result = _service.GetPolicy(["system"], kind);
        var secretRead = result.Policy.Explain(Member(nameof(TagTestSubject.Password)), PermissionAction.Read);

        // Assert
        Assert.Null(result.Error);
        Assert.True(result.Policy.CanRead(Member(nameof(TagTestSubject.Plain))));
        Assert.False(result.Policy.CanWrite(Member(nameof(TagTestSubject.Host))));
        Assert.False(secretRead.IsAllowed);
        Assert.True(secretRead.IsDeniedBySystem);
        Assert.Null(secretRead.DeniedBy);
        await StatusAssert.EqualAsync(null, () => system.Status);
    }

    [Theory]
    [InlineData("lightoperator")]
    [InlineData("light-operator.2")]
    [InlineData("system")]
    public void WhenARoleNameFollowsTheNameRule_ThenItHasNoError(string name)
    {
        // Act
        var error = AuthorizationService.GetRoleNameError(name);

        // Assert
        Assert.Null(error);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("OPERATOR")]
    [InlineData("System")]
    [InlineData("a/b")]
    [InlineData("light operator")]
    [InlineData("kitchen ")]
    [InlineData(" kitchen")]
    [InlineData("kit\tchen")]
    [InlineData("light\u200Boperator")]
    [InlineData("kitchen\U000E0041")] // a tag character, outside the BMP
    [InlineData("\u06A9\u062A\u0627\u0628\u200C\u062E\u0627\u0646\u0647")]
    [InlineData("\U0001F9D1\u200D\U0001F373 kitchen")]
    public void WhenARoleNameBreaksTheNameRule_ThenItsErrorNamesTheRule(string name)
    {
        // Act
        var error = AuthorizationService.GetRoleNameError(name);

        // Assert
        Assert.NotNull(error);
        Assert.Equal(NameRules.GetNameError(name, "role name"), error);
    }

    [Fact]
    public void WhenARoleNameIsABuiltInName_ThenItIsReserved()
    {
        // Act
        var error = AuthorizationService.GetRoleNameError(BuiltInRoles.OperatorName);

        // Assert
        Assert.Equal("The name 'operator' is reserved for a built-in role.", error);
    }

    [Fact]
    public async Task WhenACustomRoleNameBreaksTheNameRule_ThenItIsUnavailableWithAStatusAndOtherRolesStillCompile()
    {
        // Arrange
        const string name = "";
        var invalid = new Role { Allow = [ReadPlain()] };
        AddAuthorization((name, invalid), ("good", new Role { Allow = [ReadPlain()] }));
        var expectedStatus = NameRules.GetNameError(name, "role name");

        // Act
        var invalidResult = _service.GetPolicy([name]);
        var goodResult = _service.GetPolicy(["good"]);
        var readerResult = _service.GetPolicy([BuiltInRoles.ReaderName]);

        // Assert
        Assert.NotNull(expectedStatus);
        Assert.Same(AuthorizationPolicy.DenyAll, invalidResult.Policy);
        Assert.Equal(name.Length == 0 ? "A role name is empty." : $"Role '{name}' is unavailable: {expectedStatus}", invalidResult.Error);
        Assert.Equal(expectedStatus, _service.GetUnavailableRoles()[name]);
        Assert.DoesNotContain(name, _service.GetRoleNames());
        Assert.Null(goodResult.Error);
        Assert.Null(readerResult.Error);
        await StatusAssert.EqualAsync(expectedStatus, () => invalid.Status);
    }

    [Fact]
    public void WhenARoleIsNamedInAnotherCase_ThenItIsUnknown()
    {
        // Arrange
        AddAuthorization(("custom", new Role { Allow = [ReadPlain()] }), ("including", new Role { Includes = ["Custom"] }));

        // Act
        var custom = _service.GetPolicy(["Custom"]);
        var including = _service.GetPolicy(["including"]);
        var builtIn = _service.GetPolicy(["Reader"]);
        var both = _service.GetPolicy(["custom", "Custom"]);

        // Assert
        Assert.Equal("Role 'Custom' is not defined.", custom.Error);
        Assert.Equal("Role 'Custom' is not defined.", both.Error);
        Assert.Equal("Role 'including' includes 'Custom', which is not defined.", including.Error);
        Assert.Equal("Role 'Reader' is not defined.", builtIn.Error);
    }

    [Fact]
    public async Task WhenTwoAuthorizationsExist_ThenEachHasAStatusAndCustomRolesAreDeniedWhileBuiltInRolesWork()
    {
        // Arrange
        var role = new Role { Allow = [ReadPlain()] };
        var first = new Authorization { Roles = new Dictionary<string, Role> { ["plainreader"] = role } };
        var second = new Authorization();
        _root.Children = new Dictionary<string, IInterceptorSubject>
        {
            ["Authorization"] = first,
            ["Authorization2"] = second
        };

        // Act
        var customResult = _service.GetPolicy(["plainreader"]);
        var builtInResult = _service.GetPolicy([BuiltInRoles.OperatorName]);

        // Assert
        Assert.Same(AuthorizationPolicy.DenyAll, customResult.Policy);
        Assert.Contains("Only one Authorization subject is allowed", customResult.Error);
        Assert.Null(builtInResult.Error);
        Assert.True(builtInResult.Policy.CanWrite(Member(nameof(TagTestSubject.Temperature))));
        const string expected = "Only one Authorization subject is allowed; remove the others. Custom roles are unavailable until then.";
        await StatusAssert.EqualAsync(expected, () => first.Status);
        await StatusAssert.EqualAsync(expected, () => second.Status);
        await StatusAssert.EqualAsync(expected, () => role.Status);
        Assert.DoesNotContain("plainreader", _service.GetRoleNames());
    }

    [Fact]
    public async Task WhenTheDuplicateAuthorizationIsRemoved_ThenTheCustomRolesWorkAgainAndTheStatusesClear()
    {
        // Arrange
        var role = new Role { Allow = [ReadPlain()] };
        var first = new Authorization { Roles = new Dictionary<string, Role> { ["plainreader"] = role } };
        _root.Children = new Dictionary<string, IInterceptorSubject>
        {
            ["Authorization"] = first,
            ["Authorization2"] = new Authorization()
        };
        Assert.NotNull(_service.GetPolicy(["plainreader"]).Error);
        await StatusAssert.EqualAsync(AuthorizationSnapshot.SeveralAuthorizationsStatus, () => first.Status);
        await StatusAssert.EqualAsync(AuthorizationSnapshot.SeveralAuthorizationsStatus, () => role.Status);

        // Act
        _root.Children = new Dictionary<string, IInterceptorSubject> { ["Authorization"] = first };
        var result = _service.GetPolicy(["plainreader"]);

        // Assert
        Assert.Null(result.Error);
        await StatusAssert.EqualAsync(null, () => first.Status);
        await StatusAssert.EqualAsync(null, () => role.Status);
    }

    [Fact]
    public void WhenTheRulesOfARoleChange_ThenTheNextPolicyReflectsThemAndTheEarlierOneDoesNotChange()
    {
        // Arrange
        var role = new Role { Allow = [ReadPlain()] };
        AddAuthorization(("custom", role));
        var before = _service.GetPolicy(["custom"]).Policy;

        // Act
        role.Allow = [new PermissionRule { Tags = [MemberTags.State], Actions = [PermissionAction.Read] }];
        var after = _service.GetPolicy(["custom"]).Policy;

        // Assert
        Assert.NotSame(before, after);
        Assert.True(before.CanRead(Member(nameof(TagTestSubject.Plain))));
        Assert.False(before.CanRead(Member(nameof(TagTestSubject.Temperature))));
        Assert.False(after.CanRead(Member(nameof(TagTestSubject.Plain))));
        Assert.True(after.CanRead(Member(nameof(TagTestSubject.Temperature))));
    }

    // The service notices only a replaced collection, so a collection changed in place would keep the earlier policy.
    [Theory]
    [InlineData(typeof(Role), nameof(Role.Includes))]
    [InlineData(typeof(Role), nameof(Role.Allow))]
    [InlineData(typeof(Role), nameof(Role.Deny))]
    [InlineData(typeof(Authorization), nameof(Authorization.Roles))]
    public void WhenTheRolesAreExposed_ThenTheirCollectionsCannotBeChangedInPlace(Type type, string propertyName)
    {
        // Arrange
        var propertyType = type.GetProperty(propertyName)!.PropertyType;

        // Act
        Type[] interfaces = [propertyType, .. propertyType.GetInterfaces()];

        // Assert
        Assert.DoesNotContain(interfaces, candidate => candidate.IsGenericType && candidate.GetGenericTypeDefinition() == typeof(ICollection<>));
    }

    [Fact]
    public void WhenARoleIsAdded_ThenTheNextPolicyResolvesIt()
    {
        // Arrange
        var authorization = AddAuthorization();
        Assert.NotNull(_service.GetPolicy(["late"]).Error);

        // Act
        authorization.Roles = new Dictionary<string, Role> { ["late"] = new Role { Allow = [ReadPlain()] } };
        var result = _service.GetPolicy(["late"]);

        // Assert
        Assert.Null(result.Error);
    }

    [Fact]
    public void WhenARoleIncludesEverything_ThenTheClosureContainsItAndTheHolderIsAFullAdministrator()
    {
        // Arrange
        AddAuthorization(("admins", new Role { Includes = [BuiltInRoles.EverythingName] }));

        // Act
        var closure = _service.GetPrincipal(["admins"], PrincipalKind.Person).RoleClosure;

        // Assert
        Assert.Contains(BuiltInRoles.EverythingName, closure);
        Assert.Contains("admins", closure);
        Assert.True(_service.GetPrincipal(["admins"], PrincipalKind.Person).IsFullAdministrator);
        Assert.False(_service.GetPrincipal(["ADMINS"], PrincipalKind.Person).IsFullAdministrator);
        Assert.False(_service.GetPrincipal([BuiltInRoles.OperatorName], PrincipalKind.Person).IsFullAdministrator);
    }

    [Fact]
    public void WhenRolesWithEverythingDoNotCompile_ThenTheHolderIsNoFullAdministrator()
    {
        // Arrange
        AddAuthorization();

        // Act
        var isFullAdministrator = _service.GetPrincipal([BuiltInRoles.EverythingName, "unknown"], PrincipalKind.Person).IsFullAdministrator;

        // Assert
        Assert.Contains(BuiltInRoles.EverythingName, _service.GetPrincipal([BuiltInRoles.EverythingName, "unknown"], PrincipalKind.Person).RoleClosure);
        Assert.False(isFullAdministrator);
        Assert.True(_service.GetPrincipal([BuiltInRoles.EverythingName], PrincipalKind.Person).IsFullAdministrator);
    }

    [Fact]
    public void WhenARoleInTheClosureDeniesAdminister_ThenTheHolderIsNoFullAdministrator()
    {
        // Arrange
        AddAuthorization(
            ("noadmin", new Role { Deny = [new PermissionRule { Paths = ["Devices/**"], Actions = [AuthorizationActions.Administer] }] }),
            ("admins", new Role { Includes = [BuiltInRoles.EverythingName, "noadmin"] }),
            ("nowrite", new Role { Deny = [new PermissionRule { Paths = ["Devices/**"], Actions = [PermissionAction.Write] }] }));

        // Act
        var isDirectlyFullAdministrator = _service.GetPrincipal([BuiltInRoles.EverythingName, "noadmin"], PrincipalKind.Person).IsFullAdministrator;
        var isIncludedFullAdministrator = _service.GetPrincipal(["admins"], PrincipalKind.Person).IsFullAdministrator;
        var isWithOtherDenyFullAdministrator = _service.GetPrincipal([BuiltInRoles.EverythingName, "nowrite"], PrincipalKind.Person).IsFullAdministrator;

        // Assert
        Assert.False(isDirectlyFullAdministrator);
        Assert.False(isIncludedFullAdministrator);
        Assert.True(isWithOtherDenyFullAdministrator);
    }

    [Fact]
    public void WhenThePolicyOfTheSameRolesIsAskedForDifferentKinds_ThenTheyDiffer()
    {
        // Arrange
        AddAuthorization(("admins", new Role { Includes = [BuiltInRoles.EverythingName] }));

        // Act
        var person = _service.GetPolicy(["admins"], PrincipalKind.Person).Policy;
        var agent = _service.GetPolicy(["admins"], PrincipalKind.NonHuman).Policy;

        // Assert
        Assert.True(person.IsAllowed(Member("Configure"), AuthorizationActions.Administer));
        Assert.False(agent.IsAllowed(Member("Configure"), AuthorizationActions.Administer));
    }

    [Fact]
    public void WhenTheSameNamesAreAskedInAnotherOrderAndTwice_ThenTheCachedPolicyIsReturned()
    {
        // Arrange
        AddAuthorization(("custom", new Role { Allow = [ReadPlain()] }));

        // Act
        var first = _service.GetPolicy(["custom", BuiltInRoles.ReaderName]);
        var second = _service.GetPolicy(["reader", "custom", "custom"]);

        // Assert
        Assert.Same(first.Policy, second.Policy);
    }

    [Fact]
    public void WhenPrincipalsInTheGraphNameARole_ThenTheyAreFoundUntilTheyLeave()
    {
        // Arrange
        var first = new TestPrincipal(_context) { Roles = ["custom"] };
        var second = new TestPrincipal(_context) { Roles = ["custom", BuiltInRoles.ReaderName] };
        _root.Children = new Dictionary<string, IInterceptorSubject>(_root.Children) { ["first"] = first, ["second"] = second };

        // Act
        var naming = _service.GetPrincipalsNaming("custom");
        _root.Children = new Dictionary<string, IInterceptorSubject>(_root.Children.Where(child => child.Key != "first"));
        var afterRemoval = _service.GetPrincipalsNaming("custom");

        // Assert
        Assert.Equal(2, naming.Count);
        Assert.Same(second, Assert.Single(afterRemoval));
    }

    [Fact]
    public void WhenAnAuthorizationHoldsTheBuiltInRoles_ThenTheirEntriesHaveNoStatus()
    {
        // Arrange
        var authorization = new Authorization();
        _root.Children = new Dictionary<string, IInterceptorSubject> { ["Authorization"] = authorization };
        var operatorRole = authorization.Roles[BuiltInRoles.OperatorName];

        // Act
        var names = _service.GetRoleNames();

        // Assert
        Assert.Null(operatorRole.Status);
        Assert.Null(operatorRole.Warning);
        Assert.Null(_service.GetPolicy([BuiltInRoles.OperatorName]).Error);
        Assert.Equal(BuiltInRoles.All.Select(role => role.Name), names);
    }

    [Fact]
    public async Task WhenSeveralAuthorizationsExist_ThenTheirBuiltInEntriesHaveNoStatus()
    {
        // Arrange
        var first = new Authorization { Roles = new Dictionary<string, Role> { ["First"] = new() } };
        var second = new Authorization();
        _root.Children = new Dictionary<string, IInterceptorSubject> { ["Authorization"] = first, ["Authorization2"] = second };
        first.ReplaceRoles([new AuthorizationRole { Name = "First" }]);

        // Act
        _ = _service.GetRoleNames();

        // Assert
        await StatusAssert.EqualAsync(AuthorizationSnapshot.SeveralAuthorizationsStatus, () => first.Roles["First"].Status);
        Assert.Null(first.Roles[BuiltInRoles.ReaderName].Status);
        Assert.Null(second.Roles[BuiltInRoles.ReaderName].Status);
    }

    [Fact]
    public void WhenAPrincipalNamesARoleThatDoesNotExist_ThenItIsFoundByThatName()
    {
        // Arrange
        var principal = new TestPrincipal(_context) { Roles = ["later"] };
        _root.Children = new Dictionary<string, IInterceptorSubject>(_root.Children) { ["principal"] = principal };

        // Act
        var naming = _service.GetPrincipalsNaming("later");

        // Assert
        Assert.Same(principal, Assert.Single(naming));
    }

    [Fact]
    public void WhenRoleNamesAreListed_ThenTheBuiltInRolesComeFirstAndUnusableCustomRolesAreLeftOut()
    {
        // Arrange
        AddAuthorization(
            ("zeta", new Role()),
            ("alpha", new Role()),
            ("everything", new Role()),
            ("twin", new Role()),
            ("Twin", new Role()));

        // Act
        var names = _service.GetRoleNames();

        // Assert
        Assert.Equal([BuiltInRoles.ReaderName, BuiltInRoles.OperatorName, BuiltInRoles.AgentName, BuiltInRoles.EverythingName, "alpha", "twin", "zeta"], names);
    }

    [Fact]
    public void WhenCustomRolesCannotBeUsedBecauseOfTheirNames_ThenTheyAreListedAsUnavailableWithTheReason()
    {
        // Arrange
        AddAuthorization(
            ("zeta", new Role()),
            ("everything", new Role()),
            ("twin", new Role()),
            ("Twin", new Role()));

        // Act
        var unavailable = _service.GetUnavailableRoles();

        // Assert
        Assert.Equal(["Twin"], unavailable.Keys);
        Assert.Equal(NameRules.GetNameError("Twin", "role name"), unavailable["Twin"]);
    }

    [Fact]
    public void WhenSeveralAuthorizationsExist_ThenTheirCustomRolesAreListedAsUnavailable()
    {
        // Arrange
        var first = new Authorization { Roles = new Dictionary<string, Role> { ["first"] = new() } };
        var second = new Authorization { Roles = new Dictionary<string, Role> { ["second"] = new() } };
        _root.Children = new Dictionary<string, IInterceptorSubject> { ["Authorization"] = first, ["Authorization2"] = second };

        // Act
        var unavailable = _service.GetUnavailableRoles();

        // Assert
        Assert.Equal(["first", "second"], unavailable.Keys.Order(StringComparer.Ordinal));
        Assert.All(unavailable.Values, reason => Assert.Equal(AuthorizationSnapshot.SeveralAuthorizationsStatus, reason));
    }

    [Fact]
    public async Task WhenARoleBecomesInvalidWithoutAPolicyBeingAsked_ThenItsStatusIsUpdated()
    {
        // Arrange
        var role = new Role { Allow = [ReadPlain()] };
        AddAuthorization(("custom", role));
        _ = _service.GetRoleNames();
        await StatusAssert.EqualAsync(null, () => role.Status);

        // Act
        role.Allow = [new PermissionRule { Paths = ["/Home"], Actions = [PermissionAction.Read] }];

        // Assert
        await StatusAssert.ContainsAsync("'custom'", () => role.Status);
    }

    [Fact]
    public async Task WhenARoleChanges_ThenPoliciesChangedIsRaisedAndTheNextPolicyHasTheChange()
    {
        // Arrange
        var role = new Role { Allow = [ReadPlain()] };
        AddAuthorization(("custom", role));
        var policyBefore = _service.GetPolicy(["custom"]).Policy;
        var raised = 0;
        _service.PoliciesChanged += () => Interlocked.Increment(ref raised);

        // Act
        role.Allow = [];

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => Volatile.Read(ref raised) > 0, message: "PoliciesChanged should be raised.");
        Assert.True(policyBefore.CanRead(Member(nameof(TagTestSubject.Plain))));
        Assert.False(_service.GetPolicy(["custom"]).Policy.CanRead(Member(nameof(TagTestSubject.Plain))));
    }

    [Fact]
    public async Task WhenADenyPatternNamesAnEntry_ThenTheRoleHasAWarningAndStaysUsable()
    {
        // Arrange
        var role = new Role
        {
            Allow = [ReadPlain()],
            Deny = [new PermissionRule { Paths = ["Kitchen"], Actions = [PermissionAction.Read] }]
        };
        AddAuthorizationWithKitchen(("custom", role));

        // Act
        var result = _service.GetPolicy(["custom"]);

        // Assert
        Assert.Null(result.Error);
        Assert.NotSame(AuthorizationPolicy.DenyAll, result.Policy);
        Assert.True(result.Policy.CanRead(Member(nameof(TagTestSubject.Plain))));
        await StatusAssert.EqualAsync(
            "Path pattern 'Kitchen' names a subject, not a member, and matches nothing; use 'Kitchen/**' for the subject and everything below it, or 'Kitchen/*' for its members.",
            () => role.Warning);
        await StatusAssert.EqualAsync(null, () => role.Status);
    }

    [Fact]
    public async Task WhenSeveralPatternsNameEntries_ThenTheWarningListsEachOnce()
    {
        // Arrange
        var role = new Role
        {
            Allow = [new PermissionRule { Paths = ["Kitchen", "Authorization"], Actions = [PermissionAction.Read] }],
            Deny = [new PermissionRule { Paths = ["Kitchen"], Actions = [PermissionAction.Read] }]
        };
        AddAuthorizationWithKitchen(("custom", role));

        // Act
        _ = _service.GetPolicy(["custom"]);

        // Assert
        await StatusAssert.EqualAsync(
            "Path pattern 'Kitchen' names a subject, not a member, and matches nothing; use 'Kitchen/**' for the subject and everything below it, or 'Kitchen/*' for its members. " +
            "Path pattern 'Authorization' names a subject, not a member, and matches nothing; use 'Authorization/**' for the subject and everything below it, or 'Authorization/*' for its members.",
            () => role.Warning);
    }

    [Theory]
    [InlineData("Kitchen/**")]
    [InlineData("Kitchen/*")]
    [InlineData("Kitchen/Plain")]
    [InlineData("Kitchen/Child")]
    [InlineData("Missing")]
    public async Task WhenAPatternDoesNotNameAnEntry_ThenTheRoleHasNoWarning(string pattern)
    {
        // Arrange
        var role = WithUnsetStatuses(new Role { Deny = [new PermissionRule { Paths = [pattern], Actions = [PermissionAction.Read] }] });
        AddAuthorizationWithKitchen(("custom", role));

        // Act
        var result = _service.GetPolicy(["custom"]);

        // Assert
        Assert.Null(result.Error);
        await StatusAssert.EqualAsync(null, () => role.Status);
        await StatusAssert.EqualAsync(null, () => role.Warning);
    }

    [Fact]
    public async Task WhenAPatternWithAWildcardWouldNameAnEntry_ThenItIsNotChecked()
    {
        // Arrange
        var role = WithUnsetStatuses(new Role { Deny = [new PermissionRule { Paths = ["Kitchen*"], Actions = [PermissionAction.Read] }] });
        _root.Children = new Dictionary<string, IInterceptorSubject>
        {
            ["Kitchen*"] = new TagTestSubject(),
            ["Authorization"] = new Authorization { Roles = new Dictionary<string, Role> { ["custom"] = role } }
        };

        // Act
        var result = _service.GetPolicy(["custom"]);

        // Assert
        Assert.Null(result.Error);
        await StatusAssert.EqualAsync(null, () => role.Warning);
    }

    [Fact]
    public async Task WhenTheRuleNamingAnEntryIsFixed_ThenTheWarningIsCleared()
    {
        // Arrange
        var role = new Role { Deny = [new PermissionRule { Paths = ["Kitchen"], Actions = [PermissionAction.Read] }] };
        AddAuthorizationWithKitchen(("custom", role));
        _ = _service.GetPolicy(["custom"]);
        await StatusAssert.NotNullAsync(() => role.Warning);

        // Act
        role.Deny = [new PermissionRule { Paths = ["Kitchen/**"], Actions = [PermissionAction.Read] }];

        // Assert
        await StatusAssert.EqualAsync(null, () => role.Warning);
        await StatusAssert.EqualAsync(null, () => role.Status);
    }

    [Fact]
    public async Task WhenAGetterOnAPatternsPathThrows_ThenThePolicyCompilesAndTheRoleHasNoWarning()
    {
        // Arrange
        var role = WithUnsetStatuses(new Role
        {
            Allow = [ReadPlain()],
            Deny = [new PermissionRule { Paths = ["Kitchen/Broken/Plain"], Actions = [PermissionAction.Read] }]
        });
        _root.Children = new Dictionary<string, IInterceptorSubject>
        {
            ["Kitchen"] = new ThrowingGetterSubject(),
            ["Subject"] = _subject.Subject,
            ["Authorization"] = new Authorization { Roles = new Dictionary<string, Role> { ["custom"] = role } }
        };

        // Act
        var result = _service.GetPolicy(["custom"]);

        // Assert
        Assert.Null(result.Error);
        Assert.True(result.Policy.CanRead(Member(nameof(TagTestSubject.Plain))));
        await StatusAssert.EqualAsync(null, () => role.Status);
        await StatusAssert.EqualAsync(null, () => role.Warning);
    }

    [Fact]
    public async Task WhenTheRootIsNotLoaded_ThenEveryPolicyDeniesAllWithoutAnErrorStatusOfTheRoles()
    {
        // Arrange
        var context = TestContext.Create();
        var custom = WithUnsetStatuses(new Role { Allow = [ReadPlain()] });
        var reserved = new Role();
        var holder = new TestRoot(context)
        {
            Children = new Dictionary<string, IInterceptorSubject>
            {
                ["Authorization"] = new Authorization
                {
                    Roles = new Dictionary<string, Role> { ["custom"] = custom, [BuiltInRoles.ReaderName] = reserved }
                }
            }
        };
        using var service = new AuthorizationService(context, () => null);

        // Act
        var builtIn = service.GetPolicy([BuiltInRoles.ReaderName]);
        var customResult = service.GetPolicy(["custom"]);

        // Assert
        Assert.Same(AuthorizationPolicy.DenyAll, builtIn.Policy);
        Assert.Equal(AuthorizationService.GraphNotLoadedError, builtIn.Error);
        Assert.Same(AuthorizationPolicy.DenyAll, customResult.Policy);
        Assert.Equal(AuthorizationService.GraphNotLoadedError, customResult.Error);
        await StatusAssert.EqualAsync($"The name '{BuiltInRoles.ReaderName}' is reserved for a built-in role.", () => reserved.Status);
        await StatusAssert.EqualAsync(null, () => custom.Status);
        Assert.Empty(service.GetUnavailableRoles());
        GC.KeepAlive(holder);
    }

    [Fact]
    public async Task WhenTheRootIsLoadedAfterThePolicyWasRequested_ThenPoliciesChangedIsRaisedAndThePolicyCompiles()
    {
        // Arrange
        var context = TestContext.Create();
        IInterceptorSubject? root = null;
        using var service = new AuthorizationService(context, () => Volatile.Read(ref root));
        var before = service.GetPolicy([BuiltInRoles.ReaderName]);
        var raised = 0;
        service.PoliciesChanged += () => Interlocked.Increment(ref raised);

        // Act
        IInterceptorSubject loaded = new TestRoot();
        Volatile.Write(ref root, loaded);
        loaded.Context.AddFallbackContext(context);

        // Assert
        Assert.Equal(AuthorizationService.GraphNotLoadedError, before.Error);
        await AsyncTestHelpers.WaitUntilAsync(() => Volatile.Read(ref raised) > 0, message: "PoliciesChanged should be raised.");
        var after = service.GetPolicy([BuiltInRoles.ReaderName]);
        Assert.Null(after.Error);
        Assert.NotSame(AuthorizationPolicy.DenyAll, after.Policy);
    }

    [Fact]
    public async Task WhenTheServiceIsDisposed_ThenItsContextNoLongerHoldsIt()
    {
        // Arrange
        var context = TestContext.Create();

        // Act
        var service = CreateAndDisposeService(context);

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(
            () =>
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                return !service.IsAlive;
            },
            message: "The disposed service is still reachable.");
        GC.KeepAlive(context);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference CreateAndDisposeService(IInterceptorSubjectContext context)
    {
        var service = new AuthorizationService(context, () => null);
        service.Dispose();
        return new WeakReference(service);
    }

    private Authorization AddAuthorization(params (string Name, Role Role)[] roles)
    {
        var authorization = new Authorization
        {
            Roles = roles.ToDictionary(entry => entry.Name, entry => entry.Role)
        };
        _root.Children = new Dictionary<string, IInterceptorSubject> { ["Authorization"] = authorization };
        return authorization;
    }

    // The kitchen is added together with the authorization, so that the first snapshot already sees it. The subject is
    // added below the root, outside the kitchen, because a subject outside the root matches every path deny.
    private void AddAuthorizationWithKitchen(params (string Name, Role Role)[] roles)
    {
        _root.Children = new Dictionary<string, IInterceptorSubject>
        {
            ["Kitchen"] = new TagTestSubject(),
            ["Subject"] = _subject.Subject,
            ["Authorization"] = new Authorization { Roles = roles.ToDictionary(entry => entry.Name, entry => entry.Role) }
        };
    }

    // A role's statuses start as null, so a null assertion on a fresh role could pass before any snapshot wrote them.
    private static Role WithUnsetStatuses(Role role)
    {
        role.Status = "unset";
        role.Warning = "unset";
        return role;
    }

    private RegisteredSubjectProperty Member(string name) => _subject.TryGetProperty(name)!;

    private static PermissionRule ReadPlain() =>
        new() { Paths = [PlainPattern], Actions = [PermissionAction.Read] };
}
