using Bunit;
using HomeBlaze.Abstractions.Metadata;
using HomeBlaze.Components.Operations;
using HomeBlaze.Components.Tests.Access;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using MudBlazor;
using MudBlazor.Services;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Xunit;

namespace HomeBlaze.Components.Tests;

/// <summary>The confirmation of an operation names the operation and the subject.</summary>
public sealed class MethodConfirmationDialogTests : BunitContext, IAsyncLifetime
{
    public MethodConfirmationDialogTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddMudServices(options => options.PopoverOptions.CheckForPopoverProvider = false);
    }

    public Task InitializeAsync() => Task.CompletedTask;

    // MudBlazor's services only dispose asynchronously, which xUnit 2 calls through IAsyncLifetime alone.
    Task IAsyncLifetime.DisposeAsync() => DisposeAsync().AsTask();

    [Fact]
    public async Task WhenTheSubjectHasATitle_ThenTheConfirmationNamesTheOperationAndTheSubject()
    {
        // Arrange
        var subject = new AccessTestLock(CreateContext());

        // Act
        var provider = await ShowConfirmationAsync(subject, new TestUserPermissions());

        // Assert
        Assert.Equal("Unlock Front door?", GetTitle(provider));
        Assert.Equal(["Cancel", "Unlock"], GetButtons(provider));
    }

    [Fact]
    public async Task WhenTheSubjectHasNoTitle_ThenTheConfirmationNamesTheOperationAlone()
    {
        // Arrange
        var subject = new AccessTestRow(CreateContext());

        // Act
        var provider = await ShowConfirmationAsync(subject, new TestUserPermissions());

        // Assert
        Assert.Equal("Unlock?", GetTitle(provider));
        Assert.Equal(["Cancel", "Unlock"], GetButtons(provider));
    }

    [Fact]
    public async Task WhenThePersonMayNotReadTheSubject_ThenTheConfirmationDoesNotNameIt()
    {
        // Arrange
        var subject = new AccessTestLock(CreateContext());
        var permissions = new Mock<HomeBlaze.Authorization.Abstractions.IUserPermissions>();
        permissions.Setup(user => user.CanInvoke(It.IsAny<Namotion.Interceptor.Registry.Abstractions.RegisteredSubjectProperty>())).Returns(true);

        // Act
        var provider = await ShowConfirmationAsync(subject, permissions.Object);

        // Assert
        Assert.Equal("Unlock?", GetTitle(provider));
    }

    private static IInterceptorSubjectContext CreateContext() => InterceptorSubjectContext.Create().WithRegistry();

    private static string GetTitle(IRenderedComponent<MudDialogProvider> provider) =>
        provider.Find(".mud-dialog-title").TextContent.Trim();

    private static string[] GetButtons(IRenderedComponent<MudDialogProvider> provider) =>
        provider.FindAll(".mud-dialog-actions button").Select(button => button.TextContent.Trim()).ToArray();

    private async Task<IRenderedComponent<MudDialogProvider>> ShowConfirmationAsync(
        IInterceptorSubject subject, HomeBlaze.Authorization.Abstractions.IUserPermissions permissions)
    {
        var method = new MethodMetadata(_ => null) { Kind = MethodKind.Operation, Title = "Unlock", RequiresConfirmation = true };
        var member = subject.TryGetRegisteredSubject()!.AddProperty("Unlock", typeof(MethodMetadata), _ => method, null);
        var provider = Render<MudDialogProvider>();
        var dialogService = Services.GetRequiredService<IDialogService>();

        // The invocation completes only once the dialog is answered, which these tests leave open.
        _ = provider.InvokeAsync(() => OperationInvoker.InvokeAsync(
            dialogService, Services, permissions, member, CancellationToken.None));
        await provider.WaitForAssertionAsync(() => provider.Find(".mud-dialog-actions"));
        return provider;
    }
}
