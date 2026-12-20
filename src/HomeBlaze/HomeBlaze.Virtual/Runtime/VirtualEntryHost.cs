using HomeBlaze.Abstractions;
using HomeBlaze.Virtual.Model;
using HomeBlaze.Virtual.Validation;
using Microsoft.Extensions.Logging;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;

namespace HomeBlaze.Virtual.Runtime;

/// <summary>
/// What a subject with virtual entries does when its context attaches and detaches: validates the entries, adds them as
/// properties and runs the integrals. The subject calls <see cref="Attach"/> and <see cref="Detach"/> from its lifecycle
/// handler, under the lifecycle lock, and shows <see cref="Issues"/> and <see cref="Waiting"/> in its status.
/// </summary>
internal sealed class VirtualEntryHost
{
    private readonly IVirtualEntryOwner _subject;
    private readonly VirtualRuntime _runtime;
    private volatile string? _issues;
    private volatile string? _waiting;

    public VirtualEntryHost(IVirtualEntryOwner subject, VirtualRuntime runtime)
    {
        _subject = subject;
        _runtime = runtime;
        _runtime.Integrals.WaitingChanged = waiting =>
        {
            _waiting = waiting;
            Changed?.Invoke();
        };
    }

    /// <summary>Names the subject in logs: its path when it attached, otherwise its title. Set by <see cref="Attach"/>.</summary>
    public string Label { get; private set; } = "";

    /// <summary>What is wrong with the entries, one issue after the other, or null when nothing is.</summary>
    public string? Issues => _issues;

    /// <summary>What the integrals wait for to continue from their recorded sum, or null.</summary>
    public string? Waiting => _waiting;

    /// <summary>Called when <see cref="Waiting"/> changed, on the thread of the timer of the integrals.</summary>
    public Action? Changed { get; set; }

    /// <summary>
    /// Validates the entries, adds them as properties and starts the integrals. False when the subject has no registry;
    /// <see cref="Issues"/> then tells why.
    /// </summary>
    public bool Attach()
    {
        var entries = _subject.GetEntries();
        var subjectName = entries.Rules.SubjectName;
        // The registry has placed the subject by now, so its path is known.
        var ownPath = _runtime.Resolver.GetPath(_subject, PathStyle.Canonical);
        Label = ownPath ?? (_subject as ITitleProvider)?.Title ?? "without a title";
        // Only the subject's own entries: the editor checks cycles across subjects, and a read that closes one gets no
        // value at runtime instead of overflowing the stack.
        var issues = VirtualPropertyValidator.Validate(entries, ownPath, otherSubjects: null, out var rejected);

        // Of an earlier attach, also when this one fails.
        _waiting = null;
        if (_subject.TryGetRegisteredSubject() is not { } registered)
        {
            var message = $"The {subjectName} needs a context with a registry.";
            _runtime.Logger.LogError("The {SubjectName} {Label} added no properties: {Message}", subjectName, Label, message);
            _issues = message;
            return false;
        }

        _runtime.TakenNames.Clear();
        VirtualPropertyMaterializer.Apply(registered, entries.Properties, prefix: null, rejected, _runtime);
        issues = issues.AddRange(_runtime.TakenNames);

        _issues = null;
        if (!issues.IsEmpty)
        {
            _issues = string.Join("; ", issues.Select(issue => $"{issue.Path}: {issue.Message}"));
            _runtime.Logger.LogWarning("The {SubjectName} {Label} skipped entries: {Issues}", subjectName, Label, _issues);
        }

        _runtime.Integrals.Start();
        return true;
    }

    /// <summary>Stops the integrals.</summary>
    public void Detach() => _runtime.Integrals.Stop();
}
