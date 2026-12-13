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
        Assert.True(administrator.CanRead(registeredDevice));
        Assert.True(administrator.RemembersSubjectRead(registeredDevice));

        // Act
        _root.Children = new Dictionary<string, IInterceptorSubject>();
        reader.CanRead(_root.TryGetRegisteredSubject()!);

        // Assert
        Assert.False(administrator.RemembersSubjectRead(registeredDevice));
    }

    [Fact]
    public void WhenAReaderHoldsAnOlderGraphVersionThanTheMemo_ThenItDecidesWithoutStoringIntoTheMemo()
    {
        // Arrange
        var device = new PathTestSubject { Name = "Device" };
        _root.Children = new Dictionary<string, IInterceptorSubject> { ["Device"] = device };
        var registeredDevice = device.TryGetRegisteredSubject()!;
        var permissions = TestPrincipals.Administrator(_service);
        permissions.CanRead(_root.TryGetRegisteredSubject()!);
        permissions.DropStaleMemos(_service.GraphVersion + 1);

        // Act
        var canRead = permissions.CanRead(registeredDevice);

        // Assert
        Assert.True(canRead);
        Assert.False(permissions.RemembersSubjectRead(registeredDevice));
    }

    [Fact]
    public void WhenMemosOfAnOlderOrTheSameGraphVersionAreDropped_ThenTheCurrentMemoIsKept()
    {
        // Arrange
        var device = new PathTestSubject { Name = "Device" };
        _root.Children = new Dictionary<string, IInterceptorSubject> { ["Device"] = device };
        var registeredDevice = device.TryGetRegisteredSubject()!;
        var permissions = TestPrincipals.Administrator(_service);
        permissions.CanRead(registeredDevice);

        // Act
        permissions.DropStaleMemos(_service.GraphVersion);
        permissions.DropStaleMemos(_service.GraphVersion - 1);

        // Assert
        Assert.True(permissions.RemembersSubjectRead(registeredDevice));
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

    [Fact]
    public void WhenARoleAllowsExecuteWithoutRead_ThenTheOperationIsNotInvocable()
    {
        // Arrange
        var device = AddDevice(new Dictionary<string, Role>
        {
            ["start-without-read"] = new()
            {
                Includes = [BuiltInRoles.ReaderName],
                Allow = [new PermissionRule { Paths = ["Device/Start"], Actions = [AuthorizationActions.Execute] }],
                Deny = [new PermissionRule { Paths = ["Device/Start"], Actions = [PermissionAction.Read] }]
            }
        });
        var permissions = PrincipalPermissions.Create(_service, ["start-without-read"], PrincipalKind.Person, isAdministrator: false);
        var start = GetMember(device, "Start");

        // Act
        var canInvoke = permissions.CanInvoke(start);

        // Assert
        Assert.True(permissions.Principal.Policy.IsAllowed(start, AuthorizationActions.Execute));
        Assert.True(permissions.CanRead(device.TryGetRegisteredSubject()!));
        Assert.False(canInvoke);
    }

    [Fact]
    public void WhenARoleAllowsWriteWithoutRead_ThenThePropertyIsNotWritable()
    {
        // Arrange
        var device = AddDevice(new Dictionary<string, Role>
        {
            ["plain-without-read"] = new()
            {
                Includes = [BuiltInRoles.ReaderName],
                Allow = [new PermissionRule { Paths = ["Device/Plain"], Actions = [PermissionAction.Write] }],
                Deny = [new PermissionRule { Paths = ["Device/Plain"], Actions = [PermissionAction.Read] }]
            }
        });
        var permissions = PrincipalPermissions.Create(_service, ["plain-without-read"], PrincipalKind.Person, isAdministrator: false);
        var plain = GetMember(device, nameof(TagTestSubject.Plain));

        // Act
        var canWrite = permissions.CanWrite(plain);

        // Assert
        Assert.True(permissions.Principal.Policy.CanWrite(plain));
        Assert.True(permissions.CanRead(device.TryGetRegisteredSubject()!));
        Assert.False(canWrite);
    }

    [Fact]
    public void WhenARoleAllowsHistoryWithoutRead_ThenHistoryIsDenied()
    {
        // Arrange
        var device = AddDevice(new Dictionary<string, Role>
        {
            ["history-without-read"] = new()
            {
                Includes = [BuiltInRoles.ReaderName],
                Deny = [new PermissionRule { Paths = ["Device/Temperature"], Actions = [PermissionAction.Read] }]
            }
        });
        var permissions = PrincipalPermissions.Create(_service, ["history-without-read"], PrincipalKind.Person, isAdministrator: false);
        var temperature = GetMember(device, nameof(TagTestSubject.Temperature));

        // Act
        var canReadHistory = permissions.CanReadHistory(temperature);

        // Assert
        Assert.True(permissions.Principal.Policy.IsAllowed(temperature, AuthorizationActions.History));
        Assert.True(permissions.CanRead(device.TryGetRegisteredSubject()!));
        Assert.False(canReadHistory);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WhenARoleAllowsWritingMetadataWithoutReadingIt_ThenTheMetadataIsNotWritable(bool metadataExists)
    {
        // Arrange
        var device = AddDevice(new Dictionary<string, Role>
        {
            ["metadata-without-read"] = new()
            {
                Includes = [BuiltInRoles.OperatorName],
                Deny = [new PermissionRule { Tags = [MemberTags.Metadata], Actions = [PermissionAction.Read] }]
            }
        });
        var registeredDevice = device.TryGetRegisteredSubject()!;
        if (metadataExists)
        {
            TestMetadata.AddSubjectMetadata(registeredDevice);
        }

        var permissions = PrincipalPermissions.Create(_service, ["metadata-without-read"], PrincipalKind.Person, isAdministrator: false);
        var operatorPermissions = PrincipalPermissions.Create(_service, [BuiltInRoles.OperatorName], PrincipalKind.Person, isAdministrator: false);

        // Act
        var canWriteMetadata = permissions.CanWriteMetadata(registeredDevice, null);

        // Assert
        Assert.True(permissions.Principal.Policy.CanWriteMetadata(registeredDevice, null));
        Assert.True(operatorPermissions.CanWriteMetadata(registeredDevice, null));
        Assert.False(canWriteMetadata);
    }

    [Fact]
    public void WhenAnAdministratorWritesASecretOfASubjectHoldingOnlySecrets_ThenItSucceeds()
    {
        // Arrange: the configuration attribute of the secret is its only other member, so the deny leaves none readable
        var vault = new SecretsOnlyTestSubject();
        _root.Children = new Dictionary<string, IInterceptorSubject>
        {
            ["Vault"] = vault,
            ["Authorization"] = new Authorization
            {
                Roles = new Dictionary<string, Role>
                {
                    ["no-attributes"] = new() { Deny = [new PermissionRule { Tags = [MemberTags.Attribute], Actions = [PermissionAction.Read] }] }
                }
            }
        };
        var administrator = PrincipalPermissions.Create(_service, ["no-attributes"], PrincipalKind.Person, isAdministrator: true);
        var apiKey = GetMember(vault, nameof(SecretsOnlyTestSubject.ApiKey));

        // Act
        var canWrite = administrator.CanWrite(apiKey);

        // Assert
        Assert.True(canWrite);
        Assert.True(administrator.CanAdminister(apiKey));
        Assert.False(administrator.CanRead(apiKey));
        Assert.False(administrator.CanRead(vault.TryGetRegisteredSubject()!));
    }

    [Fact]
    public void WhenTheSubjectOfASecretCannotBeReached_ThenTheSecretIsNotWritable()
    {
        // Arrange
        var vault = new SecretsOnlyTestSubject();
        _root.Children = new Dictionary<string, IInterceptorSubject>
        {
            ["Vault"] = vault,
            ["Authorization"] = new Authorization
            {
                Roles = new Dictionary<string, Role>
                {
                    ["no-children"] = new() { Deny = [new PermissionRule { Paths = ["Children"], Actions = [PermissionAction.Read] }] }
                }
            }
        };
        var administrator = PrincipalPermissions.Create(_service, ["no-children"], PrincipalKind.Person, isAdministrator: true);
        var apiKey = GetMember(vault, nameof(SecretsOnlyTestSubject.ApiKey));

        // Act
        var canWrite = administrator.CanWrite(apiKey);

        // Assert
        Assert.True(administrator.Principal.Policy.CanWrite(apiKey));
        Assert.False(administrator.Principal.Policy.ExplainReadable(vault.TryGetRegisteredSubject()!).IsReachable);
        Assert.False(canWrite);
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
