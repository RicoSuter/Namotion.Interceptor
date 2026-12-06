using HomeBlaze.Services;
using HomeBlaze.Authorization.Abstractions;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry.Abstractions;

namespace HomeBlaze.Components.Tests.Access;

/// <summary>
/// A viewer that may do everything except what the sets name. A member of a subject in <see cref="NotVisible"/> is neither
/// read, written, run nor edited, and its metadata is not written. A configuration member is written only when the viewer may
/// administer it. A member it may not read has no readable history either.
/// A method that requires administration runs only when the viewer may administer its member.
/// Linked into HomeBlaze.AI.Tests, HomeBlaze.Storage.Tests, HomeBlaze.Authorization.Blazor.Tests, HomeBlaze.Automation.Blazor.Tests,
/// HomeBlaze.History.Blazor.Tests, HomeBlaze.Host.Services.Tests, HomeBlaze.Host.Tests, HomeBlaze.Installation.Tests,
/// HomeBlaze.Storage.Blazor.Tests and the widget tests of the device and service libraries.
/// The sets may change during a test; <see cref="RaiseChanged"/> then tells the components.
/// </summary>
public sealed class TestUserPermissions : IUserPermissions
{
    /// <summary>The members the viewer may not read.</summary>
    public HashSet<RegisteredSubjectProperty> CannotRead { get; init; } = [];

    /// <summary>The members the viewer may not write.</summary>
    public HashSet<RegisteredSubjectProperty> CannotWrite { get; init; } = [];

    /// <summary>The subjects whose metadata the viewer may not write, or that of the property, whether or not it exists.</summary>
    public HashSet<(IInterceptorSubject Subject, string? PropertyName)> CannotWriteMetadata { get; init; } = [];

    /// <summary>The members whose methods the viewer may not run.</summary>
    public HashSet<RegisteredSubjectProperty> CannotInvoke { get; init; } = [];

    /// <summary>The contents of the pages the viewer may not edit.</summary>
    public HashSet<RegisteredSubjectProperty> CannotEdit { get; init; } = [];

    /// <summary>The members the viewer may not administer.</summary>
    public HashSet<RegisteredSubjectProperty> CannotAdminister { get; init; } = [];

    /// <summary>The members whose recorded history the viewer may not read.</summary>
    public HashSet<RegisteredSubjectProperty> CannotReadHistory { get; init; } = [];

    /// <summary>The subjects the viewer may not see.</summary>
    public HashSet<IInterceptorSubject> NotVisible { get; init; } = new(ReferenceEqualityComparer.Instance);

    /// <summary>The roles the viewer holds, including the roles they include; <see cref="GetActThrough"/> answers from it.</summary>
    public HashSet<string> HeldRoles { get; init; } = [];

    /// <summary>
    /// The roles of the viewer with deny rules; <see cref="GetActThrough"/> names those the given roles
    /// do not name, as this viewer knows no included roles.
    /// </summary>
    public HashSet<string> RolesWithDenyRules { get; init; } = [];

    /// <summary>The members whose value the viewer is shown otherwise than it is, each with the value shown.</summary>
    public Dictionary<RegisteredSubjectProperty, object?> ShownValues { get; init; } = [];

    public event Action? Changed;

    public bool CanRead(RegisteredSubjectProperty member) => !CannotRead.Contains(member) && IsVisible(member.Parent);

    public object? GetValue(RegisteredSubjectProperty member) => ShownValues.TryGetValue(member, out var value) ? value : member.GetValue();

    public bool CanWrite(RegisteredSubjectProperty member) =>
        IsVisible(member.Parent) && (member.IsConfigurationProperty() ? CanAdminister(member) : !CannotWrite.Contains(member));

    public bool CanWriteMetadata(RegisteredSubject subject, string? propertyName) =>
        !CannotWriteMetadata.Contains((subject.Subject, propertyName)) && IsVisible(subject) &&
        MetadataTargets.CanHaveMetadata(subject, propertyName);

    public bool CanInvoke(RegisteredSubjectProperty member) =>
        !CannotInvoke.Contains(member) &&
        IsVisible(member.Parent) && (member.TryGetMethodMetadata()?.RequiresAdministration != true || CanAdminister(member));

    public bool CanEdit(RegisteredSubjectProperty member) => !CannotEdit.Contains(member) && IsVisible(member.Parent);

    /// <summary>Called with the member right before <see cref="CanAdminister"/> answers, so that a test can change the sets between two checks.</summary>
    public Action<RegisteredSubjectProperty>? AdministerChecking { get; set; }

    public bool CanAdminister(RegisteredSubjectProperty member)
    {
        AdministerChecking?.Invoke(member);
        return !CannotAdminister.Contains(member);
    }

    public bool CanReadHistory(RegisteredSubjectProperty member) => CanRead(member) && !CannotReadHistory.Contains(member);

    public bool IsVisible(RegisteredSubject subject) => !NotVisible.Contains(subject.Subject);

    /// <summary>
    /// Allowed when <see cref="HeldRoles"/> holds every role, or everything, and the roles name each of
    /// <see cref="RolesWithDenyRules"/>; for an empty set, when the viewer holds everything.
    /// </summary>
    public ActThroughResult GetActThrough(IReadOnlyCollection<string> roles)
    {
        if (roles.Count == 0)
        {
            return new ActThroughResult(IsHeld("everything"), [], []);
        }

        var missingRoles = IsHeld("everything") ? [] : roles.Where(role => !IsHeld(role)).ToList();
        var missingRolesWithDenyRules = RolesWithDenyRules.Where(role => !roles.Contains(role, StringComparer.Ordinal)).ToList();
        return new ActThroughResult(missingRoles.Count == 0 && missingRolesWithDenyRules.Count == 0, missingRoles, missingRolesWithDenyRules);
    }

    private bool IsHeld(string role) => HeldRoles.Contains(role, StringComparer.Ordinal);

    /// <summary>The number of handlers subscribed to <see cref="Changed"/>.</summary>
    public int ChangedSubscriberCount => Changed?.GetInvocationList().Length ?? 0;

    /// <summary>Raises <see cref="Changed"/>, as the application does after a role change.</summary>
    public void RaiseChanged() => Changed?.Invoke();
}
