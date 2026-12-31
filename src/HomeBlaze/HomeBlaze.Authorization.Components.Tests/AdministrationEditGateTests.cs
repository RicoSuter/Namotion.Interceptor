using Bunit;
using HomeBlaze.Services;
using Microsoft.AspNetCore.Components;
using MudBlazor;
using Namotion.Interceptor;
using Namotion.Interceptor.Authorization;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using Xunit;

namespace HomeBlaze.Authorization.Components.Tests;

/// <summary>
/// The editor of a role is offered only to a viewer who may invoke its edit operation, through which it saves, and the
/// preview of a role, which shows the members of any subject, only to a viewer who may administer the roles.
/// </summary>
public sealed class AdministrationEditGateTests : RoleEditorTestContext
{
    [Fact]
    public void WhenTheViewerMayNotAdministerTheEditOperationOfARole_ThenTheRoleOffersThemNoEditor()
    {
        // Arrange
        var role = Graph.GetRole("kitchen");
        var canEditBefore = Permissions.CanInvokeEditOperation(role);

        // Act
        Permissions.CannotAdminister.Add(GetMember(role, "Edit"));

        // Assert
        Assert.True(canEditBefore);
        Assert.False(Permissions.CanInvokeEditOperation(role));
    }

    [Fact]
    public async Task WhenTheViewerMayNotAdministerTheRoles_ThenThePreviewOfARoleIsNotRendered()
    {
        // Arrange
        Permissions.CannotAdminister.Add(GetMember(Graph.Authorization, nameof(Authorization.Roles)));

        // Act
        var component = RenderEditor(Graph.GetRole("kitchen"));
        var tabs = component.FindComponent<MudTabs>();
        await component.InvokeAsync(() => tabs.Instance.ActivatePanelAsync(3));

        // Assert
        Assert.Empty(component.FindAll("[data-testid='role-preview-path']"));
    }

    [Fact]
    public async Task WhenTheViewerMayNotAdministerTheRoles_ThenAPathChosenInThePreviewShowsNothing()
    {
        // Arrange
        Permissions.CannotAdminister.Add(GetMember(Graph.Authorization, nameof(Authorization.Roles)));
        var preview = Render<RolePreview>(parameters => parameters
            .Add(component => component.Role, new AuthorizationRole { Name = "kitchen", Includes = [BuiltInRoles.ReaderName] })
            .Add(component => component.Authorization, Graph.Authorization));

        // Act
        await preview.Find("[data-testid='role-preview-path'] input").InputAsync(new ChangeEventArgs { Value = "/Devices" });

        // Assert
        Assert.Empty(preview.FindAll("[data-testid='role-preview-readable']"));
        Assert.Empty(preview.FindAll("[data-testid='role-preview-matrix']"));
    }

    private static RegisteredSubjectProperty GetMember(IInterceptorSubject subject, string name) =>
        subject.TryGetRegisteredSubject()!.TryGetProperty(name)!;
}
