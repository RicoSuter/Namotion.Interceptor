using System.ComponentModel;
using System.Text.Json.Serialization;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Security;
using HomeBlaze.Authorization.Internal;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Authorization;

namespace HomeBlaze.Authorization;

/// <summary>
/// A custom role of an <see cref="Authorization"/>, keyed by name in <see cref="Authorization.Roles"/>: the roles it
/// includes and its allow and deny rules. A list is replaced, not changed in place.
/// </summary>
[Description("Custom role with the rules it allows and denies")]
[DisplayName("Role")]
[SubjectIcon("Badge")]
[ExcludeFromCreation]
[InterceptorSubject]
public partial class Role : IConfigurable, IHiddenFromConnectors
{
    /// <summary>
    /// The names of the built-in or custom roles whose rules this role includes.
    /// </summary>
    [Configuration]
    public partial IReadOnlyList<string> Includes { get; set; }

    /// <summary>
    /// The rules whose matches are allowed.
    /// </summary>
    [Configuration]
    [JsonConverter(typeof(PermissionRulesJsonConverter))]
    public partial IReadOnlyList<PermissionRule> Allow { get; set; }

    /// <summary>
    /// The rules whose matches are denied, whichever role allowed them.
    /// </summary>
    [Configuration]
    [JsonConverter(typeof(PermissionRulesJsonConverter))]
    public partial IReadOnlyList<PermissionRule> Deny { get; set; }

    /// <summary>
    /// Why the role cannot be used, such as a compile error or a reserved name, or null.
    /// </summary>
    [State]
    public partial string? Status { get; internal set; }

    /// <summary>
    /// Hints about rules that likely do not do what they say, such as a path pattern that names a subject instead of a
    /// member, or null. The role stays usable.
    /// </summary>
    [State]
    public partial string? Warning { get; internal set; }

    public Role()
    {
        Includes = [];
        Allow = [];
        Deny = [];
        Status = null;
        Warning = null;
    }

    public Task ApplyConfigurationAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
