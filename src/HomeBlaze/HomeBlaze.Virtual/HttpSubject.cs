using System.Collections.Frozen;
using System.ComponentModel;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Common;
using HomeBlaze.Abstractions.Networking;
using HomeBlaze.Authorization;
using HomeBlaze.Services;
using HomeBlaze.Virtual.Http;
using HomeBlaze.Virtual.Model;
using HomeBlaze.Virtual.Runtime;
using HomeBlaze.Virtual.Validation;
using Microsoft.Extensions.Logging;
using Namotion.Interceptor;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Tracking.Lifecycle;

namespace HomeBlaze.Virtual;

/// <summary>
/// A subject whose properties are read from the JSON answers of <see cref="Sources"/>, computed from other subjects or bound
/// to them, as configured in <see cref="Properties"/>. It reads while it is attached; a change of the
/// sources or properties creates the subject again.
/// </summary>
[Category("Virtual")]
[Description("Subject whose properties are read from JSON over HTTP, computed or bound to other subjects.")]
[DisplayName("HTTP subject")]
[SubjectIcon("Http")]
[InterceptorSubject]
public partial class HttpSubject :
    IConfigurable, IMonitoredService, IConnectionState, ILastUpdatedProvider, ITitleProvider, IIconProvider, IVirtualEntryOwner, ILifecycleHandler
{
    private readonly VirtualRuntime _runtime;
    private readonly VirtualEntryHost _entryHost;
    private readonly HttpPolling _polling;
    private readonly StatusUpdater _statusUpdater;

    /// <summary>Creates an HTTP subject; the services come from dependency injection and include the <see cref="AuthorizationService"/> that <c>AddHomeBlazeAuthorization</c> registers.</summary>
    public HttpSubject(SubjectPathResolver pathResolver, AuthorizationService authorizationService, ILogger<HttpSubject> logger, TimeProvider? timeProvider = null)
        : this(HttpSourceReader.CreateClient(), pathResolver, authorizationService, logger, timeProvider ?? TimeProvider.System)
    {
    }

    internal HttpSubject(HttpClient client, SubjectPathResolver pathResolver, AuthorizationService authorizationService, ILogger<HttpSubject> logger, TimeProvider timeProvider)
    {
        _runtime = new VirtualRuntime(pathResolver, UnattendedReadPermissions.For(authorizationService), logger);
        _entryHost = new VirtualEntryHost(this, _runtime);
        _polling = new HttpPolling(new HttpSourceReader(client, timeProvider), timeProvider, logger);
        _statusUpdater = new StatusUpdater(UpdateStatus);
        _polling.Changed = _statusUpdater.Invoke;
        Status = ServiceStatus.Stopped;
    }

    /// <summary>The title of the subject.</summary>
    [Configuration]
    public partial string? Title { get; set; }

    /// <summary>The URLs to read JSON from, by the name that JSON entries refer to.</summary>
    [Configuration(RecreateOnChange = true)]
    public partial IReadOnlyDictionary<string, HttpSource>? Sources { get; set; }

    /// <summary>The entries that become the properties of the subject, by name.</summary>
    [Configuration(RecreateOnChange = true)]
    public partial IReadOnlyDictionary<string, VirtualProperty>? Properties { get; set; }

    /// <summary>Whether the last read of every valid source succeeded; false while detached.</summary>
    [State(IsDiscrete = true, Position = 900)]
    public partial bool IsConnected { get; internal set; }

    /// <inheritdoc />
    [State(IsDiscrete = true, Position = 910)]
    public partial ServiceStatus Status { get; internal set; }

    /// <inheritdoc />
    [State(Position = 911)]
    public partial string? StatusMessage { get; internal set; }

    /// <summary>When a source was last read successfully since the subject attached, or null.</summary>
    [State(Position = 950)]
    public partial DateTimeOffset? LastUpdated { get; internal set; }

    /// <inheritdoc />
    public string? IconName => "Http";

    /// <summary>Red for an error, yellow when only some sources fail, otherwise neutral; never null.</summary>
    // Null would let the host show a subject that is not connected in red, also while it starts or has no source.
    [Derived]
    public string? IconColor => Status switch
    {
        ServiceStatus.Error => "Error",
        ServiceStatus.Running when !IsConnected => "Warning",
        _ => "Default"
    };

    /// <summary>
    /// The rules of the entries of an HTTP subject: its declared properties are reserved. Without the names of its sources,
    /// which each subject adds from its <see cref="Sources"/>.
    /// </summary>
    // Not initialized in place: the generated DefaultProperties is initialized after the fields of this file.
    public static VirtualEntryRules EntryRules => field ??= new("HTTP subject", DefaultProperties.Keys.ToFrozenSet());

    VirtualEntries IVirtualEntryOwner.GetEntries() => new(
        Properties,
        EntryRules with { SourceNames = Sources?.Keys.ToHashSet(StringComparer.Ordinal) ?? [] });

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
            var hasProperties = _entryHost.Attach();
            // Copies of the entries and dictionaries, as the lists are the ones of the runtime.
            _polling.Start(
                _entryHost.Label,
                Sources ?? FrozenDictionary<string, HttpSource>.Empty,
                [.. _runtime.JsonEntries],
                [.. _runtime.JsonDictionaries],
                readSources: hasProperties);
            _statusUpdater.Invoke();
        }
        else if (change.IsContextDetach)
        {
            _polling.Stop();
            _statusUpdater.Invoke();
        }
    }

    // The only place that writes the status. Called by the lifecycle and the loops of the sources through the updater,
    // which runs it again when an input changed meanwhile. Each of them changes its input before it calls, so a status
    // that was computed before a detach does not stay.
    private void UpdateStatus()
    {
        var status = _polling.GetStatus(_entryHost.Issues);
        StatusMessage = status.Message;
        LastUpdated = status.LastUpdated;

        // Connected is written before a better status and after a worse one, as an observer would otherwise see a subject
        // that runs without all of its sources, such as by a yellow icon, when its only source fails.
        if (status.IsConnected)
        {
            IsConnected = true;
        }

        Status = status.Status;
        IsConnected = status.IsConnected;
    }
}
