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
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Tracking.Lifecycle;

namespace HomeBlaze.Virtual;

/// <summary>
/// A subject whose properties are computed from other subjects, bound to them or added up over time, as configured in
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
    private readonly VirtualEntryHost _host;
    private readonly StatusUpdater _statusUpdater;

    /// <summary>Creates a virtual subject; the services come from dependency injection.</summary>
    public VirtualSubject(SubjectPathResolver pathResolver, ILogger<VirtualSubject> logger, TimeProvider? timeProvider = null)
    {
        _host = new VirtualEntryHost(this, new VirtualRuntime(pathResolver, timeProvider ?? TimeProvider.System, logger));
        _statusUpdater = new StatusUpdater(UpdateStatusMessage);
        _host.Changed = _statusUpdater.Invoke;
        Status = ServiceStatus.Stopped;
    }

    /// <summary>The rules of the entries of a virtual subject: its declared properties are reserved.</summary>
    // Not initialized in place: the generated DefaultProperties is initialized after the fields of this file.
    public static VirtualEntryRules EntryRules => field ??= new("virtual subject", DefaultProperties.Keys.ToFrozenSet());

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

    /// <inheritdoc />
    public VirtualEntries GetEntries() => new(Properties, EntryRules);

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
            _statusUpdater.Invoke();
        }
        else if (change.IsContextDetach)
        {
            _host.Detach();
            Status = ServiceStatus.Stopped;
            StatusMessage = null;
        }
    }

    // Called by the lifecycle and by the timer of the integrals, through the updater.
    private void UpdateStatusMessage()
    {
        var issues = _host.Issues;
        var waiting = _host.Waiting;
        StatusMessage = (issues, waiting) switch
        {
            (null, _) => waiting,
            (_, null) => issues,
            _ => $"{issues}; {waiting}"
        };

        // Detached while the timer was running.
        if (Status == ServiceStatus.Stopped)
        {
            StatusMessage = null;
        }
    }
}
