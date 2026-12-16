using HomeBlaze.Authentication.Blazor.Tests.Permissions.TestGraph;
using HomeBlaze.Authorization;
using Namotion.Interceptor;
using Namotion.Interceptor.Authorization;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Testing;
using Xunit;

namespace HomeBlaze.Authentication.Blazor.Tests.Permissions;

/// <summary>
/// Whether a subject and a member may be read follows changes of the roles and of the graph, although the
/// answers are remembered.
/// </summary>
public class SubjectReadabilityTests
{
    // Reads everything but what is below /Hidden.
    private static readonly AuthorizationRole NoHiddenRole = new()
    {
        Name = "no-hidden",
        Includes = [BuiltInRoles.ReaderName],
        Deny = [new PermissionRule { Paths = ["Hidden/**"], Actions = [PermissionAction.Read] }]
    };

    // Reads everything but the device.
    private static readonly AuthorizationRole NoDeviceRole = new()
    {
        Name = "no-device",
        Includes = [BuiltInRoles.ReaderName],
        Deny = [new PermissionRule { Paths = ["Device/**"], Actions = [PermissionAction.Read] }]
    };

    [Fact]
    public async Task WhenTheRolesOfThePersonAreReduced_ThenASubjectReadableBeforeIsNotReadable()
    {
        // Arrange
        await using var graph = await PermissionsTestGraph.CreateAsync(roles: [BuiltInRoles.ReaderName], customRoles: [NoDeviceRole]);
        var device = graph.Device.TryGetRegisteredSubject()!;
        var readableBefore = graph.Permissions.CanRead(device);
        var changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        graph.Permissions.Changed += () => changed.TrySetResult();

        // Act
        await graph.SetRolesAsync([NoDeviceRole.Name]);

        // Assert
        Assert.True(readableBefore);
        await changed.Task.WaitAsync(TestTimeouts.Default);
        Assert.False(graph.Permissions.CanRead(device));
    }

    [Fact]
    public async Task WhenAReadableSubjectMovesBelowADeniedPath_ThenItIsNotReadable()
    {
        // Arrange
        await using var graph = await PermissionsTestGraph.CreateAsync(roles: [NoHiddenRole.Name], customRoles: [NoHiddenRole]);
        var hidden = new PermissionsTestRoot();
        graph.Root.Children = new Dictionary<string, IInterceptorSubject>(graph.Root.Children) { ["Hidden"] = hidden };
        var device = graph.Device;
        var registeredDevice = device.TryGetRegisteredSubject()!;
        var readableBefore = graph.Permissions.CanRead(registeredDevice);

        // Act
        hidden.Children = new Dictionary<string, IInterceptorSubject> { ["Device"] = device };
        var children = new Dictionary<string, IInterceptorSubject>(graph.Root.Children);
        children.Remove("Device");
        graph.Root.Children = children;

        // Assert
        Assert.True(readableBefore);
        Assert.False(graph.Permissions.CanRead(registeredDevice));
    }

    [Fact]
    public async Task WhenAReadableSubjectIsKeptUnderTheKeyOfADeniedPath_ThenItIsNotReadable()
    {
        // Arrange
        await using var graph = await PermissionsTestGraph.CreateAsync(roles: [NoHiddenRole.Name], customRoles: [NoHiddenRole]);
        var device = graph.Device;
        var registeredDevice = device.TryGetRegisteredSubject()!;
        var readableBefore = graph.Permissions.CanRead(registeredDevice);

        // Act
        var children = new Dictionary<string, IInterceptorSubject>(graph.Root.Children);
        children.Remove("Device");
        children["Hidden"] = device;
        graph.Root.Children = children;

        // Assert
        Assert.True(readableBefore);
        Assert.Same(registeredDevice, device.TryGetRegisteredSubject());
        Assert.False(graph.Permissions.CanRead(registeredDevice));
    }

    [Fact]
    public async Task WhenAnUnreadableSubjectMovesOutOfTheDeniedPath_ThenItIsReadable()
    {
        // Arrange
        await using var graph = await PermissionsTestGraph.CreateAsync(roles: [NoHiddenRole.Name], customRoles: [NoHiddenRole]);
        var device = graph.Device;
        var hidden = new PermissionsTestRoot { Children = new Dictionary<string, IInterceptorSubject> { ["Device"] = device } };
        var children = new Dictionary<string, IInterceptorSubject>(graph.Root.Children) { ["Hidden"] = hidden };
        children.Remove("Device");
        graph.Root.Children = children;
        var registeredDevice = device.TryGetRegisteredSubject()!;
        var readableBefore = graph.Permissions.CanRead(registeredDevice);

        // Act
        graph.Root.Children = new Dictionary<string, IInterceptorSubject>(graph.Root.Children) { ["Device"] = device };
        hidden.Children = new Dictionary<string, IInterceptorSubject>();

        // Assert
        Assert.False(readableBefore);
        Assert.True(graph.Permissions.CanRead(registeredDevice));
    }

    [Fact]
    public async Task WhenAReadableMemberMovesBelowADeniedPath_ThenItIsNoLongerReadable()
    {
        // Arrange
        await using var graph = await PermissionsTestGraph.CreateAsync(roles: [NoHiddenRole.Name], customRoles: [NoHiddenRole]);
        var device = graph.Device;
        var temperature = device.TryGetRegisteredSubject()!.TryGetProperty("Temperature")!;
        var readableBefore = graph.Permissions.CanRead(temperature);

        // Act
        var children = new Dictionary<string, IInterceptorSubject>(graph.Root.Children);
        children.Remove("Device");
        children["Hidden"] = device;
        graph.Root.Children = children;

        // Assert
        Assert.True(readableBefore);
        Assert.False(graph.Permissions.CanRead(temperature));
    }
}
