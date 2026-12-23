using System.Collections.Frozen;
using System.ComponentModel;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Services;
using HomeBlaze.Virtual.Model;
using HomeBlaze.Virtual.Runtime;
using HomeBlaze.Virtual.Validation;
using Microsoft.Extensions.Logging;
using Namotion.Interceptor;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Tracking.Lifecycle;

namespace HomeBlaze.Virtual;

/// <summary>
/// A subject whose properties are computed from other subjects or bound to them, as configured in
/// <see cref="Properties"/>. The properties are added when the subject attaches; a change of them creates the subject
/// again.
/// </summary>
[Category("Virtual")]
[Description("Subject whose properties are computed from or bound to other subjects.")]
[DisplayName("Virtual subject")]
[SubjectIcon("AccountTree")]
[InterceptorSubject]
public partial class VirtualSubject : IConfigurable, IMonitoredService, ITitleProvider, IIconProvider, IVirtualSubject, IVirtualEntryOwner, ILifecycleHandler
{
    private readonly VirtualRuntime _runtime;
    private readonly VirtualEntryHost _host;

    /// <summary>Creates a virtual subject; the services come from dependency injection.</summary>
    public VirtualSubject(SubjectPathResolver pathResolver, ILogger<VirtualSubject> logger)
    {
        _runtime = new VirtualRuntime(pathResolver, logger);
        _host = new VirtualEntryHost(this, _runtime);
        Status = ServiceStatus.Stopped;
    }

    /// <summary>The rules of the entries of a virtual subject: its declared properties are reserved, and it has no sources.</summary>
    // Not initialized in place: the generated DefaultProperties is initialized after the fields of this file.
    internal static VirtualEntryRules EntryRules => field ??= new("virtual subject", DefaultProperties.Keys.ToFrozenSet());

    /// <summary>The title of the subject.</summary>
    [Configuration]
    public partial string? Title { get; set; }

    /// <summary>The entries that become the properties of the subject, by name.</summary>
    [Configuration(RecreateOnChange = true)]
    public partial IReadOnlyDictionary<string, VirtualProperty>? Properties { get; set; }

    /// <inheritdoc />
    [State(IsDiscrete = true, Position = 910)]
    public partial ServiceStatus Status { get; internal set; }

    /// <inheritdoc />
    [State(Position = 911)]
    public partial string? StatusMessage { get; internal set; }

    /// <inheritdoc />
    public string? IconName => "AccountTree";

    /// <inheritdoc />
    [Derived]
    public string? IconColor => Status == ServiceStatus.Error ? "Error" : null;

    /// <summary>
    /// Gets the entries of the other virtual subjects in the graph of this one by their canonical paths, to find cycles
    /// across virtual subjects with <see cref="VirtualPropertyValidator"/>. Empty while this subject is in no graph.
    /// </summary>
    public IReadOnlyDictionary<string, IReadOnlyDictionary<string, VirtualProperty>?> GetOtherVirtualSubjects()
    {
        var subjects = new Dictionary<string, IReadOnlyDictionary<string, VirtualProperty>?>(StringComparer.Ordinal);
        if (((IInterceptorSubject)this).Context.TryGetService<ISubjectRegistry>() is { } registry)
        {
            foreach (var subject in registry.KnownSubjects.Keys)
            {
                if (subject is VirtualSubject other && !ReferenceEquals(other, this) &&
                    _runtime.Resolver.GetPath(other, PathStyle.Canonical) is { } path)
                {
                    subjects[path] = other.Properties;
                }
            }
        }

        return subjects;
    }

    VirtualEntries IVirtualEntryOwner.GetEntries() => new(Properties, EntryRules);

    /// <inheritdoc />
    public Task ApplyConfigurationAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    void ILifecycleHandler.HandleLifecycleChange(SubjectLifecycleChange change)
    {
        if (!ReferenceEquals(change.Subject, this))
        {
            return;
        }

        if (change.IsContextAttach)
        {
            _host.Attach();
            Status = _host.Issues is null ? ServiceStatus.Running : ServiceStatus.Error;
            StatusMessage = _host.Issues;
        }
        else if (change.IsContextDetach)
        {
            Status = ServiceStatus.Stopped;
            StatusMessage = null;
        }
    }
}
