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
        var first = PrincipalPermissions.Create(_service, [BuiltInRoles.ReaderName], PrincipalKind.Person);
        var second = PrincipalPermissions.Create(_service, [BuiltInRoles.ReaderName], PrincipalKind.Person);

        // Assert
        Assert.Same(first, second);
        Assert.NotSame(first, PrincipalPermissions.Create(_service, [BuiltInRoles.ReaderName], PrincipalKind.NonHuman));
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
        var before = PrincipalPermissions.Create(_service, ["family"], PrincipalKind.Person);

        // Act
        family.Includes = [BuiltInRoles.OperatorName];
        var after = PrincipalPermissions.Create(_service, ["family"], PrincipalKind.Person);

        // Assert
        Assert.NotSame(before, after);
        Assert.Same(after, PrincipalPermissions.Create(_service, ["family"], PrincipalKind.Person));
    }

    [Fact]
    public void WhenTheGraphChangesAndOtherPermissionsAreChecked_ThenNoPermissionsOfTheSnapshotRememberTheOldGraph()
    {
        // Arrange
        var device = new PathTestSubject { Name = "Device" };
        _root.Children = new Dictionary<string, IInterceptorSubject> { ["Device"] = device };
        var registeredDevice = device.TryGetRegisteredSubject()!;
        var everything = PrincipalPermissions.Create(_service, [BuiltInRoles.EverythingName], PrincipalKind.Person);
        var reader = PrincipalPermissions.Create(_service, [BuiltInRoles.ReaderName], PrincipalKind.Person);
        Assert.True(everything.IsVisible(registeredDevice));
        Assert.True(everything.RemembersVisibility(registeredDevice));

        // Act
        _root.Children = new Dictionary<string, IInterceptorSubject>();
        reader.IsVisible(_root.TryGetRegisteredSubject()!);

        // Assert
        Assert.False(everything.RemembersVisibility(registeredDevice));
    }

    [Fact]
    public void WhenAReaderHoldsAnOlderGraphVersionThanTheMemo_ThenItDecidesWithoutStoringIntoTheMemo()
    {
        // Arrange
        var device = new PathTestSubject { Name = "Device" };
        _root.Children = new Dictionary<string, IInterceptorSubject> { ["Device"] = device };
        var registeredDevice = device.TryGetRegisteredSubject()!;
        var permissions = PrincipalPermissions.Create(_service, [BuiltInRoles.EverythingName], PrincipalKind.Person);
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
        var permissions = PrincipalPermissions.Create(_service, [BuiltInRoles.EverythingName], PrincipalKind.Person);
        permissions.IsVisible(registeredDevice);

        // Act
        permissions.DropStaleMemos(_service.GraphVersion);
        permissions.DropStaleMemos(_service.GraphVersion - 1);

        // Assert
        Assert.True(permissions.RemembersVisibility(registeredDevice));
    }
}
