using System.Net;
using System.Net.WebSockets;
using HomeBlaze.Abstractions;
using HomeBlaze.Authorization;
using HomeBlaze.Cameras.Components.Tests.Streaming;
using HomeBlaze.Services;
using Microsoft.Extensions.DependencyInjection;
using Namotion.Interceptor;
using Namotion.Interceptor.Authorization;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Testing;
using Xunit;

namespace HomeBlaze.Authentication.Components.Tests.Permissions;

/// <summary>Live video is sent over a WebSocket only to a person or visitor who may see the camera, and only as long as they may.</summary>
public class CameraStreamAccessTests
{
    private const string UserName = "kid";
    private const string CameraPath = "/Cameras/Door";

    private static readonly byte[] Unit = [0x65, 1, 2, 3];

    private static readonly IReadOnlyDictionary<string, string> Files = new Dictionary<string, string>
    {
        ["Cameras/Door.json"] = $$"""{ "$type": "{{typeof(TestVideoProvider).FullName}}" }"""
    };

    [Fact]
    public async Task WhenThePersonMayReadTheCamera_ThenItsVideoIsSent()
    {
        // Arrange
        await using var host = await AuthenticationTestHost.StartAsync(Files);
        using var browser = await host.AddSignedInPersonAsync(UserName, BuiltInRoles.ReaderName);

        // Act
        using var socket = await ConnectAsync(host, browser);

        // Assert
        await AssertVideoAsync(host, socket);
    }

    [Theory]
    [InlineData("Cameras/*")]
    [InlineData("Cameras/Door/**")]
    public async Task WhenTheRolesHideTheCameraOrItsFolder_ThenItsVideoIsAnsweredAsMissing(string path)
    {
        // Arrange
        await using var host = await AuthenticationTestHost.StartAsync(Files);
        await SaveRoleAsync(host, "no-cameras", path);
        using var browser = await host.AddSignedInPersonAsync(UserName, "no-cameras");

        // Act & Assert
        await AssertRefusedAsync(host, browser, HttpStatusCode.NotFound);
        Assert.Equal(0, GetCamera(host).OpenCount);
    }

    [Fact]
    public async Task WhenAVisitorIsNotSignedInAndAnonymousHoldsNoRoles_ThenTheVideoIsRefused()
    {
        // Arrange
        await using var host = await AuthenticationTestHost.StartAsync(Files);
        using var browser = host.CreateBrowser();

        // Act & Assert
        await AssertRefusedAsync(host, browser, HttpStatusCode.Redirect);
        Assert.Equal(0, GetCamera(host).OpenCount);
    }

    [Fact]
    public async Task WhenAVisitorIsNotSignedInAndAnonymousMayRead_ThenTheVideoIsSent()
    {
        // Arrange
        await using var host = await AuthenticationTestHost.StartAsync(Files);
        await SetRolesAsync(host, BuiltInUsers.AnonymousName, BuiltInRoles.ReaderName);
        using var browser = host.CreateBrowser();

        // Act
        using var socket = await ConnectAsync(host, browser);

        // Assert
        await AssertVideoAsync(host, socket);
    }

    [Theory]
    [InlineData("roles")]
    [InlineData("folder")]
    [InlineData("locked")]
    [InlineData("removed")]
    [InlineData("password reset")]
    public async Task WhenThePersonMayNoLongerSeeTheCamera_ThenTheRunningVideoEnds(string change)
    {
        // Arrange
        await using var host = await AuthenticationTestHost.StartAsync(Files);
        await SaveRoleAsync(host, "no-cameras", "Cameras/*");
        using var browser = await host.AddSignedInPersonAsync(UserName, BuiltInRoles.ReaderName);
        using var socket = await ConnectAsync(host, browser);
        await AssertVideoAsync(host, socket);

        // Act
        await (change switch
        {
            "roles" => SetRolesAsync(host, UserName),
            "folder" => SetRolesAsync(host, UserName, "no-cameras"),
            "locked" => SucceedAsync(host.AdministrationAsAdmin.SetLockedAsync(UserName, true, CancellationToken.None)),
            "removed" => SucceedAsync(host.AdministrationAsAdmin.RemoveAsync(UserName, CancellationToken.None)),
            _ => SucceedAsync(host.AdministrationAsAdmin.ResetPasswordAsync(UserName, CancellationToken.None))
        });
        GetCamera(host).Send(Unit);

        // Assert
        Assert.Equal(WebSocketMessageType.Close, await ReadAsync(socket));
        Assert.Equal(WebSocketCloseStatus.PolicyViolation, socket.CloseStatus);
        await AsyncTestHelpers.WaitUntilAsync(() => GetCamera(host).ViewerCount == 0);
    }

    private static TestVideoProvider GetCamera(AuthenticationTestHost host) =>
        host.Services.GetRequiredService<IInterceptorSubjectContext>().GetService<ISubjectRegistry>()
            .KnownSubjects.Keys.OfType<TestVideoProvider>().Single();

    private static async Task<WebSocket> ConnectAsync(AuthenticationTestHost host, TestBrowser browser)
    {
        // A wrong path would be refused as well.
        Assert.Equal(CameraPath, host.Services.GetRequiredService<SubjectPathResolver>().GetPath(GetCamera(host), PathStyle.Route));
        using var timeout = new CancellationTokenSource(TestTimeouts.Default);
        return await host.ConnectWebSocketAsync(browser, $"camera-streams{CameraPath}", timeout.Token);
    }

    private static async Task AssertRefusedAsync(AuthenticationTestHost host, TestBrowser browser, HttpStatusCode status)
    {
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => ConnectAsync(host, browser));
        Assert.Contains($"status code: {(int)status}", exception.Message);
    }

    private static async Task AssertVideoAsync(AuthenticationTestHost host, WebSocket socket)
    {
        Assert.Equal(WebSocketMessageType.Text, await ReadAsync(socket));
        Assert.Equal(WebSocketMessageType.Binary, await ReadAsync(socket));

        // A picture is sent once the next one tells how long it is shown.
        GetCamera(host).Send(Unit);
        GetCamera(host).Send(Unit);
        Assert.Equal(WebSocketMessageType.Binary, await ReadAsync(socket));
    }

    private static async Task<WebSocketMessageType> ReadAsync(WebSocket socket)
    {
        using var timeout = new CancellationTokenSource(TestTimeouts.Default);
        var buffer = new byte[4096];
        WebSocketReceiveResult result;
        do
        {
            result = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), timeout.Token);
        }
        while (!result.EndOfMessage);

        return result.MessageType;
    }

    private static async Task SaveRoleAsync(AuthenticationTestHost host, string name, string hiddenPath)
    {
        var saved = await host.Services.GetRequiredService<RoleStore>().SaveRoleAsync(null, null, new AuthorizationRole
        {
            Name = name,
            Includes = [BuiltInRoles.ReaderName],
            Deny = [new PermissionRule { Paths = [hiddenPath], Actions = [PermissionAction.Read] }]
        }, null, CancellationToken.None);
        Assert.True(saved.Succeeded, saved.Error);
    }

    private static Task SetRolesAsync(AuthenticationTestHost host, string userName, params string[] roles) =>
        SucceedAsync(host.AdministrationAsAdmin.SetRolesAsync(userName, roles, CancellationToken.None));

    private static async Task SucceedAsync(Task<UserChangeResult> change)
    {
        var result = await change;
        Assert.True(result.Succeeded, result.Error);
    }
}
