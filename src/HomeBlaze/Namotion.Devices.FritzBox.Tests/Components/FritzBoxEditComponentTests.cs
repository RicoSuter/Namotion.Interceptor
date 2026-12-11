using Bunit;
using HomeBlaze.Components.Tests.Access;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Devices.FritzBox.HomeBlaze;
using Namotion.Interceptor;
using Namotion.Interceptor.Interceptors;
using Xunit;

namespace Namotion.Devices.FritzBox.Tests.Components;

public sealed class FritzBoxEditComponentTests : WidgetAccessTestBase
{
    public FritzBoxEditComponentTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    [Fact]
    public async Task WhenTheHostAddressChanges_ThenSavingRemovesTheStoredPassword()
    {
        // Arrange
        var router = Attach(CreateRouter("stored-secret"));
        var recorder = new PasswordAtHostAddressWriteRecorder();
        ((IInterceptorSubject)router).Context.AddService<IWriteInterceptor>(recorder);
        var rendered = RenderForm(router);

        // Act
        await rendered.FindAll("input[type=text]")[1].InputAsync(new ChangeEventArgs { Value = "192.0.2.2" });
        var isValidWithoutPassword = rendered.Instance.IsValid;
        var markupWithoutPassword = rendered.Markup;
        await rendered.Find("input[type=password]").InputAsync(new ChangeEventArgs { Value = "new-secret" });
        var isValidWithPassword = rendered.Instance.IsValid;
        await rendered.InvokeAsync(() => rendered.Instance.SaveAsync(CancellationToken.None));

        // Assert
        Assert.False(isValidWithoutPassword);
        Assert.Contains("the host address has changed", markupWithoutPassword, StringComparison.Ordinal);
        Assert.DoesNotContain("leave empty to keep the current one", markupWithoutPassword, StringComparison.Ordinal);
        Assert.True(isValidWithPassword);
        Assert.Equal([null], recorder.Passwords);
        Assert.Equal("192.0.2.2", router.HostAddress);
        Assert.Equal("new-secret", router.Password);
    }

    [Fact]
    public async Task WhenTheHostAddressChangesWhileTheDialogIsOpen_ThenANewPasswordIsSavedOnlyWithTheShownHost()
    {
        // Arrange
        var router = Attach(CreateRouter("stored-secret"));
        var rendered = RenderForm(router);
        router.HostAddress = "192.0.2.9";
        var recorder = new PasswordAtHostAddressWriteRecorder();
        ((IInterceptorSubject)router).Context.AddService<IWriteInterceptor>(recorder);

        // Act
        var isValidWithoutPassword = rendered.Instance.IsValid;
        await rendered.Find("input[type=password]").InputAsync(new ChangeEventArgs { Value = "new-secret" });
        await rendered.InvokeAsync(() => rendered.Instance.SaveAsync(CancellationToken.None));

        // Assert
        Assert.False(isValidWithoutPassword);
        Assert.Equal([null], recorder.Passwords);
        Assert.Equal("192.0.2.1", router.HostAddress);
        Assert.Equal("new-secret", router.Password);
    }

    [Fact]
    public async Task WhenTheHostIsUnchanged_ThenSavingKeepsThePassword()
    {
        // Arrange
        var router = Attach(CreateRouter("stored-secret"));
        var rendered = RenderForm(router);

        // Act
        await rendered.FindAll("input[type=text]")[0].InputAsync(new ChangeEventArgs { Value = "Basement" });
        var isValid = rendered.Instance.IsValid;
        await rendered.InvokeAsync(() => rendered.Instance.SaveAsync(CancellationToken.None));

        // Assert
        Assert.True(isValid);
        Assert.Contains("leave empty to keep the current one", rendered.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("stored-secret", rendered.Markup, StringComparison.Ordinal);
        Assert.Equal("Basement", router.Name);
        Assert.Equal("192.0.2.1", router.HostAddress);
        Assert.Equal("stored-secret", router.Password);
    }

    [Fact]
    public async Task WhenTheRouterHasNoPassword_ThenOneIsRequired()
    {
        // Arrange
        var router = Attach(CreateRouter(password: null));
        var rendered = RenderForm(router);
        var isValidWithoutPassword = rendered.Instance.IsValid;

        // Act
        await rendered.Find("input[type=password]").InputAsync(new ChangeEventArgs { Value = "new-secret" });
        var isValidWithPassword = rendered.Instance.IsValid;
        await rendered.InvokeAsync(() => rendered.Instance.SaveAsync(CancellationToken.None));

        // Assert
        Assert.False(isValidWithoutPassword);
        Assert.True(isValidWithPassword);
        Assert.Equal("new-secret", router.Password);
    }

    [Fact]
    public void WhenClientsAreHidden_ThenTheEditComponentDoesNotCountThem()
    {
        // Arrange
        var router = Attach(CreateRouter("stored-secret"));
        router.Clients = new Dictionary<string, FritzBoxClient>(StringComparer.Ordinal)
        {
            ["present"] = new(router, "02:00:00:00:01:01") { IsPresent = true },
            ["absent"] = new(router, "02:00:00:00:01:02") { IsPresent = false },
            ["unreadable"] = new(router, "02:00:00:00:01:03") { IsPresent = true },
            ["hidden"] = new(router, "02:00:00:00:01:04") { IsPresent = true }
        };
        Permissions.NotVisible.Add(router.Clients["hidden"]);
        Permissions.CannotRead.Add(Member(router.Clients["unreadable"], nameof(FritzBoxClient.IsPresent)));

        // Act
        var rendered = RenderForm(router);

        // Assert
        Assert.Contains("Clients: 1 present of 3", rendered.Markup, StringComparison.Ordinal);
    }

    private static FritzBox CreateRouter(string? password) =>
        new(NullLogger<FritzBox>.Instance) { HostAddress = "192.0.2.1", Password = password };

    private IRenderedComponent<FritzBoxEditComponent> RenderForm(FritzBox router) =>
        Render<FritzBoxEditComponent>(parameters => parameters.Add(component => component.Subject, router));

    /// <summary>Records the password the router holds each time its host address is written.</summary>
    private sealed class PasswordAtHostAddressWriteRecorder : IWriteInterceptor
    {
        public List<string?> Passwords { get; } = [];

        public void WriteProperty<TProperty>(ref PropertyWriteContext<TProperty> context, WriteInterceptionDelegate<TProperty> next)
        {
            next(ref context);
            if (context.Property is { Subject: FritzBox router, Name: nameof(FritzBox.HostAddress) })
            {
                Passwords.Add(router.Password);
            }
        }
    }
}
