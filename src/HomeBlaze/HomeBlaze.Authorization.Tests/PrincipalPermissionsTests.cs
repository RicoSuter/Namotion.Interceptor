using HomeBlaze.Authorization.Tests.Subjects;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Xunit;

namespace HomeBlaze.Authorization.Tests;

public sealed class PrincipalPermissionsTests : IDisposable
{
    private readonly IInterceptorSubjectContext _context = TestContext.Create();
    private readonly TestRoot _root;
    private readonly AuthorizationService _service;

    public PrincipalPermissionsTests()
    {
        _root = new TestRoot(_context);
        _service = new AuthorizationService(_context, () => _root);
    }

    public void Dispose() => _service.Dispose();

    [Fact]
    public void WhenTheSameRolesAndKindAreAskedTwice_ThenTheSamePermissionsAreReturned()
    {
        // Act
        var first = PrincipalPermissions.Create(_service, [BuiltInRoles.ReaderName], PrincipalKind.Person, isAdministrator: false);
        var second = PrincipalPermissions.Create(_service, [BuiltInRoles.ReaderName], PrincipalKind.Person, isAdministrator: false);

        // Assert
        Assert.Same(first, second);
        Assert.NotSame(first, PrincipalPermissions.Create(_service, [BuiltInRoles.ReaderName], PrincipalKind.NonHuman, isAdministrator: false));
    }

    [Fact]
    public void WhenARoleChanges_ThenNewPermissionsAreReturned()
    {
        // Arrange
        var family = new Role { Includes = [BuiltInRoles.ReaderName] };
        _root.Children = new Dictionary<string, IInterceptorSubject>
        {
            ["Authorization"] = new Authorization { Roles = new Dictionary<string, Role> { ["family"] = family } }
        };
        var before = PrincipalPermissions.Create(_service, ["family"], PrincipalKind.Person, isAdministrator: false);

        // Act
        family.Includes = [BuiltInRoles.OperatorName];
        var after = PrincipalPermissions.Create(_service, ["family"], PrincipalKind.Person, isAdministrator: false);

        // Assert
        Assert.NotSame(before, after);
        Assert.Same(after, PrincipalPermissions.Create(_service, ["family"], PrincipalKind.Person, isAdministrator: false));
    }

    [Fact]
    public void WhenTheGraphChangesAndOtherPermissionsAreChecked_ThenNoPermissionsOfTheSnapshotRememberTheOldGraph()
    {
        // Arrange
        var device = new PathTestSubject { Name = "Device" };
        _root.Children = new Dictionary<string, IInterceptorSubject> { ["Device"] = device };
        var registeredDevice = device.TryGetRegisteredSubject()!;
        var administrator = PrincipalPermissions.Create(_service, [], PrincipalKind.Person, isAdministrator: true);
        var reader = PrincipalPermissions.Create(_service, [BuiltInRoles.ReaderName], PrincipalKind.Person, isAdministrator: false);
        Assert.True(administrator.IsVisible(registeredDevice));
        Assert.True(administrator.RemembersVisibility(registeredDevice));

        // Act
        _root.Children = new Dictionary<string, IInterceptorSubject>();
        reader.IsVisible(_root.TryGetRegisteredSubject()!);

        // Assert
        Assert.False(administrator.RemembersVisibility(registeredDevice));
    }

    [Fact]
    public void WhenAReaderHoldsAnOlderGraphVersionThanTheMemo_ThenItDecidesWithoutStoringIntoTheMemo()
    {
        // Arrange
        var device = new PathTestSubject { Name = "Device" };
        _root.Children = new Dictionary<string, IInterceptorSubject> { ["Device"] = device };
        var registeredDevice = device.TryGetRegisteredSubject()!;
        var permissions = PrincipalPermissions.Create(_service, [], PrincipalKind.Person, isAdministrator: true);
        permissions.IsVisible(_root.TryGetRegisteredSubject()!);
        permissions.DropStaleMemos(_service.GraphVersion + 1);

        // Act
        var isVisible = permissions.IsVisible(registeredDevice);

        // Assert
        Assert.True(isVisible);
        Assert.False(permissions.RemembersVisibility(registeredDevice));
    }

    [Fact]
    public void WhenMemosOfAnOlderOrTheSameGraphVersionAreDropped_ThenTheCurrentMemoIsKept()
    {
        // Arrange
        var device = new PathTestSubject { Name = "Device" };
        _root.Children = new Dictionary<string, IInterceptorSubject> { ["Device"] = device };
        var registeredDevice = device.TryGetRegisteredSubject()!;
        var permissions = PrincipalPermissions.Create(_service, [], PrincipalKind.Person, isAdministrator: true);
        permissions.IsVisible(registeredDevice);

        // Act
        permissions.DropStaleMemos(_service.GraphVersion);
        permissions.DropStaleMemos(_service.GraphVersion - 1);

        // Assert
        Assert.True(permissions.RemembersVisibility(registeredDevice));
    }
}
