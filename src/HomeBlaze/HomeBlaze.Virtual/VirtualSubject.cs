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
public partial class VirtualSubject : IConfigurable, IMonitoredService, ITitleProvider, IIconProvider, IVirtualSubject, ILifecycleHandler
{
    private const string MissingRegistryMessage = "A virtual subject needs a context with a registry.";

    private readonly VirtualRuntime _runtime;
    private string? _issues;
    private volatile string? _waiting;

    /// <summary>Creates a virtual subject; the services come from dependency injection.</summary>
    public VirtualSubject(SubjectPathResolver pathResolver, ILogger<VirtualSubject> logger, TimeProvider? timeProvider = null)
    {
        _runtime = new VirtualRuntime(pathResolver, timeProvider ?? TimeProvider.System, logger);
        _runtime.Integrals.WaitingChanged = waiting =>
        {
            _waiting = waiting;
            UpdateStatusMessage();
        };
        Status = ServiceStatus.Stopped;
    }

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
            var properties = Properties;
            // The registry has placed the subject by now, so its path is known.
            var ownPath = _runtime.Resolver.GetPath(this, PathStyle.Canonical);
            // Only the subject's own entries: the editor checks cycles across virtual subjects, and a read that closes
            // one gets no value at runtime instead of overflowing the stack.
            var issues = VirtualPropertyValidator.Validate(properties, ownPath, otherSubjects: null, out var rejected);
            if (this.TryGetRegisteredSubject() is not { } registered)
            {
                _runtime.Logger.LogError("The virtual subject {Title} added no properties: {Message}", Title, MissingRegistryMessage);
                Status = ServiceStatus.Error;
                StatusMessage = MissingRegistryMessage;
                return;
            }

            _runtime.TakenNames.Clear();
            VirtualPropertyMaterializer.Apply(registered, properties, prefix: null, rejected, _runtime);
            issues = issues.AddRange(_runtime.TakenNames);

            _issues = null;
            _waiting = null;
            if (issues.IsEmpty)
            {
                Status = ServiceStatus.Running;
            }
            else
            {
                _issues = string.Join("; ", issues.Select(issue => $"{issue.Path}: {issue.Message}"));
                _runtime.Logger.LogWarning("The virtual subject {Path} skipped entries: {Issues}", ownPath ?? Title, _issues);
                Status = ServiceStatus.Error;
            }

            UpdateStatusMessage();
            _runtime.Integrals.Start();
        }
        else if (change.IsContextDetach)
        {
            _runtime.Integrals.Stop();
            Status = ServiceStatus.Stopped;
            StatusMessage = null;
        }
    }

    // Called by the lifecycle and by the timer of the integrals.
    private void UpdateStatusMessage()
    {
        StatusMessage = (_issues, _waiting) switch
        {
            (null, _) => _waiting,
            (_, null) => _issues,
            _ => $"{_issues}; {_waiting}"
        };

        // Detached while the timer was running.
        if (Status == ServiceStatus.Stopped)
        {
            StatusMessage = null;
        }
    }
}
