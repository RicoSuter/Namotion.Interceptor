using HomeBlaze.Authorization.Abstractions;
using Microsoft.AspNetCore.Components;

namespace HomeBlaze.Components.Abstractions;

/// <summary>
/// A component outside a widget host that renders again when <see cref="IUserPermissions.Changed"/> is raised. A widget
/// hosted by <c>SubjectComponent</c> does not need it, as the host renders it again. Properties of subjects are read through
/// the read methods of <see cref="UserPermissionsReadExtensions"/>. A component that overrides <see cref="OnInitialized"/>
/// or <see cref="Dispose(bool)"/> calls the base.
/// </summary>
public abstract class PermissionsComponentBase : ComponentBase, IDisposable
{
    /// <summary>Gets the permissions of the viewer.</summary>
    [Inject]
    protected IUserPermissions Permissions { get; set; } = null!;

    protected override void OnInitialized()
    {
        Permissions.Changed += OnPermissionsChanged;
    }

    private void OnPermissionsChanged() => _ = InvokeAsync(StateHasChanged);

    public void Dispose()
    {
        Dispose(disposing: true);
        GC.SuppressFinalize(this);
    }

    /// <summary>Stops rendering again on <see cref="IUserPermissions.Changed"/>. A component that overrides it calls the base.</summary>
    /// <param name="disposing">True when called from <see cref="Dispose()"/>.</param>
    protected virtual void Dispose(bool disposing)
    {
        if (disposing)
        {
            Permissions.Changed -= OnPermissionsChanged;
        }
    }
}
