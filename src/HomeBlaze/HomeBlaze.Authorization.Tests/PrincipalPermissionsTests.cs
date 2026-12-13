using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Authorization.Tests.Subjects;
using Namotion.Interceptor;
using Namotion.Interceptor.Authorization;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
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
        var administrator = TestPrincipals.Administrator(_service);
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
        var permissions = TestPrincipals.Administrator(_service);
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
        var permissions = TestPrincipals.Administrator(_service);
        permissions.IsVisible(registeredDevice);

        // Act
        permissions.DropStaleMemos(_service.GraphVersion);
        permissions.DropStaleMemos(_service.GraphVersion - 1);

        // Assert
        Assert.True(permissions.RemembersVisibility(registeredDevice));
    }

    [Fact]
    public void WhenAnAdministratorWritesConfiguration_ThenItSucceeds()
    {
        // Arrange
        var device = AddDevice();
        var administrator = TestPrincipals.Administrator(_service);
        var operatorPermissions = PrincipalPermissions.Create(_service, [BuiltInRoles.OperatorName], PrincipalKind.Person, isAdministrator: false);
        var host = GetMember(device, nameof(TagTestSubject.Host));

        // Act
        var canWrite = administrator.CanWrite(host);

        // Assert
        Assert.True(canWrite);
        Assert.True(administrator.CanAdminister(host));
        Assert.True(administrator.CanAdministerConfiguration(device));
        Assert.False(operatorPermissions.CanWrite(host));
        Assert.False(operatorPermissions.CanAdminister(host));
    }

    [Fact]
    public void WhenAnAdministratorHoldsADenyOnExecuteOfAnAdministrationOperation_ThenItIsRefused()
    {
        // Arrange
        var device = AddDevice(new Dictionary<string, Role>
        {
            ["no-configure"] = new() { Deny = [new PermissionRule { Paths = ["Device/Configure"], Actions = [AuthorizationActions.Execute] }] }
        });
        var administrator = PrincipalPermissions.Create(_service, ["no-configure"], PrincipalKind.Person, isAdministrator: true);
        var configure = GetMember(device, "Configure");

        // Act
        var canInvoke = administrator.CanInvoke(configure);

        // Assert
        Assert.True(administrator.IsFullAdministrator);
        Assert.False(canInvoke);
        Assert.False(administrator.CanAdminister(configure));
        Assert.True(administrator.CanInvoke(GetMember(device, "Start")));
    }

    [Fact]
    public void WhenAnOperatorDeletesASubject_ThenItIsRefused()
    {
        // Arrange
        var device = AddDevice();
        var operatorPermissions = PrincipalPermissions.Create(_service, [BuiltInRoles.OperatorName], PrincipalKind.Person, isAdministrator: false);

        // Act
        var canDelete = operatorPermissions.CanAdministerHoldingMembers(device);

        // Assert
        Assert.False(canDelete);
        Assert.False(operatorPermissions.CanWrite(GetMember(_root, nameof(TestRoot.Children))));
        Assert.False(operatorPermissions.CanWrite(GetMember(device, nameof(TagTestSubject.Child))));
        Assert.True(operatorPermissions.CanWrite(GetMember(device, nameof(TagTestSubject.Plain))));
    }

    [Fact]
    public void WhenAnAdministratorDeletesASubject_ThenItSucceeds()
    {
        // Arrange
        var device = AddDevice();
        var administrator = TestPrincipals.Administrator(_service);
        var children = GetMember(_root, nameof(TestRoot.Children));

        // Act
        var canDelete = administrator.CanAdministerHoldingMembers(device);

        // Assert
        Assert.True(canDelete);
        Assert.True(administrator.CanWrite(children));
        Assert.True(administrator.CanAdminister(children));
    }

    private TagTestSubject AddDevice(Dictionary<string, Role>? roles = null)
    {
        var device = new TagTestSubject();
        var children = new Dictionary<string, IInterceptorSubject> { ["Device"] = device };
        if (roles is not null)
        {
            children["Authorization"] = new Authorization { Roles = roles };
        }

        _root.Children = children;
        return device;
    }

    private static RegisteredSubjectProperty GetMember(IInterceptorSubject subject, string name) =>
        subject.TryGetRegisteredSubject()!.TryGetProperty(name)!;
}
