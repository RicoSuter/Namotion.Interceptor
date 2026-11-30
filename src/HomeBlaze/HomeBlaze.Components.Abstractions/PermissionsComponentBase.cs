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
    // Created once per component, as a collection of subjects is filtered on every render.
    private Func<IInterceptorSubject, bool>? _canShow;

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
    /// so that a value the roles hide renders as missing. Null without a subject.
    /// </summary>
    /// <remarks>
    /// Name the type of a property that cannot be null, such as <c>Read&lt;bool&gt;</c>. For a subject or a collection of
    /// subjects, use <c>Shown</c>, which also checks the subjects.
    /// </remarks>
    protected T? Read<T>(IInterceptorSubject? subject, string propertyName, T? value)
        where T : struct =>
        CanReadShown(subject, propertyName) ? value : null;

    /// <inheritdoc cref="Read{T}(IInterceptorSubject, string, T?)"/>
    protected T? Read<T>(IInterceptorSubject? subject, string propertyName, T? value)
        where T : class =>
        CanReadShown(subject, propertyName) ? value : null;

    /// <summary>
    /// Gets <paramref name="subject"/>, held by the property <paramref name="propertyName"/> of <paramref name="holder"/>,
    /// when the viewer is shown that property and the subject; null otherwise, so that a subject the roles hide, or whose
    /// reference they hide, renders as absent. Null without a holder.
    /// </summary>
    protected TSubject? Shown<TSubject>(IInterceptorSubject? holder, string propertyName, TSubject? subject)
        where TSubject : class, IInterceptorSubject =>
        subject is not null && CanReadShown(holder, propertyName) && Permissions.CanShow(subject) ? subject : null;

    /// <summary>
    /// Gets those of <paramref name="subjects"/>, held by the property <paramref name="propertyName"/> of
    /// <paramref name="holder"/>, that the viewer is shown, so that a subject the roles hide renders as absent; null when the
    /// viewer is not shown that property, which is not the same as an empty collection. Null without a holder.
    /// </summary>
    protected IEnumerable<TSubject>? Shown<TSubject>(IInterceptorSubject? holder, string propertyName, IEnumerable<TSubject>? subjects)
        where TSubject : class, IInterceptorSubject =>
        subjects is not null && CanReadShown(holder, propertyName) ? subjects.Where<TSubject>(_canShow ??= CanShow) : null;

    /// <summary>
    /// Gets how many of <paramref name="subjects"/>, held by the property <paramref name="propertyName"/> of
    /// <paramref name="holder"/>, the viewer is shown, so that a subject the roles hide is not counted; null when the viewer
    /// is not shown that property, so that the count is left out instead of shown as zero. Null without a holder.
    /// </summary>
    protected int? CountShown(IInterceptorSubject? holder, string propertyName, IEnumerable<IInterceptorSubject>? subjects) =>
        Shown(holder, propertyName, subjects)?.Count();

    private bool CanReadShown(IInterceptorSubject? subject, string propertyName) =>
        subject is not null && Permissions.CanReadShown(subject, propertyName);

    private bool CanShow(IInterceptorSubject subject) => Permissions.CanShow(subject);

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
