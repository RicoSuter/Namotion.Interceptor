using HomeBlaze.Authorization.Abstractions;
using Microsoft.AspNetCore.Components;
using Namotion.Interceptor;

namespace HomeBlaze.Components.Abstractions;

/// <summary>
/// A component that answers from the <see cref="IUserPermissions"/> of the viewer and renders again when
/// <see cref="IUserPermissions.Changed"/> is raised. A component that overrides <see cref="OnInitialized"/> or
/// <see cref="Dispose(bool)"/> calls the base.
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

    /// <summary>
    /// Gets <paramref name="value"/> when the viewer is shown the property of the subject, see
    /// <see cref="UserPermissionsExtensions.CanReadShown(IUserPermissions, IInterceptorSubject, string)"/>; null otherwise,
    /// so that a value the roles hide renders as missing.
    /// </summary>
    protected T? Read<T>(IInterceptorSubject subject, string propertyName, T? value)
        where T : struct =>
        Permissions.CanReadShown(subject, propertyName) ? value : null;

    /// <inheritdoc cref="Read{T}(IInterceptorSubject, string, T?)"/>
    protected string? Read(IInterceptorSubject subject, string propertyName, string? value) =>
        Permissions.CanReadShown(subject, propertyName) ? value : null;

    /// <summary>
    /// Gets <paramref name="subject"/>, held by the property <paramref name="propertyName"/> of <paramref name="holder"/>,
    /// when the viewer is shown that property and the subject; null otherwise, so that a subject the roles hide, or whose
    /// reference they hide, renders as absent.
    /// </summary>
    protected TSubject? Shown<TSubject>(IInterceptorSubject holder, string propertyName, TSubject? subject)
        where TSubject : class, IInterceptorSubject =>
        subject is not null && Permissions.CanReadShown(holder, propertyName) && Permissions.CanShow(subject) ? subject : null;

    /// <summary>
    /// Gets how many of <paramref name="subjects"/>, held by the property <paramref name="propertyName"/> of
    /// <paramref name="holder"/>, the viewer is shown: none when the viewer is not shown that property, see
    /// <see cref="UserPermissionsExtensions.CanReadShown(IUserPermissions, IInterceptorSubject, string)"/>, else those it may
    /// see, so that a subject the roles hide, or whose holding property they hide, is not counted. Zero without a holder.
    /// </summary>
    protected int CountShown(IInterceptorSubject? holder, string propertyName, IEnumerable<IInterceptorSubject>? subjects) =>
        holder is not null && subjects is not null && Permissions.CanReadShown(holder, propertyName)
            ? subjects.Count(subject => Permissions.CanShow(subject))
            : 0;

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
