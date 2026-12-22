using HomeBlaze.Abstractions;
using HomeBlaze.Virtual.Model;
using HomeBlaze.Virtual.Validation;
using Microsoft.Extensions.Logging;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;

namespace HomeBlaze.Virtual.Runtime;

/// <summary>
/// What a subject with virtual entries does when its context attaches: validates the entries and adds them as properties.
/// The subject calls <see cref="Attach"/> from its lifecycle handler, under the lifecycle lock, and shows
/// <see cref="Issues"/> in its status.
/// </summary>
internal sealed class VirtualEntryHost(IVirtualEntryOwner subject, VirtualRuntime runtime)
{
    private volatile string? _issues;

    /// <summary>
    /// Names the subject within a sentence of a log: its path when it attached, otherwise its title. Set by
    /// <see cref="Attach"/>.
    /// </summary>
    public string Label { get; private set; } = "";

    /// <summary>What is wrong with the entries, one issue after the other, or null when nothing is.</summary>
    public string? Issues => _issues;

    /// <summary>
    /// Validates the entries and adds them as properties. False when the subject has no registry; <see cref="Issues"/> then
    /// tells why.
    /// </summary>
    public bool Attach()
    {
        var entries = subject.GetEntries();
        // The registry has placed the subject by now, so its path is known.
        var ownPath = runtime.Resolver.GetPath(subject, PathStyle.Canonical);
        Label = ownPath ?? (subject as ITitleProvider)?.Title ?? "a subject without a title";
        // Only the subject's own entries: the editor checks cycles across virtual subjects, and a read that closes one gets no
        // value at runtime instead of overflowing the stack.
        var issues = VirtualPropertyValidator.Validate(entries, ownPath, otherSubjects: null, out var rejected);

        if (subject.TryGetRegisteredSubject() is not { } registered)
        {
            var message = $"The {entries.Rules.SubjectName} needs a context with a registry.";
            runtime.Logger.LogError("No properties were added to {Label}: {Message}", Label, message);
            _issues = message;
            return false;
        }

        runtime.TakenNames.Clear();
        VirtualPropertyMaterializer.Apply(registered, entries.Properties, prefix: null, rejected, runtime);
        issues = issues.AddRange(runtime.TakenNames);

        _issues = null;
        if (!issues.IsEmpty)
        {
            _issues = string.Join("; ", issues.Select(issue => $"{issue.Path}: {issue.Message}"));
            runtime.Logger.LogWarning("Not all entries of {Label} are used: {Issues}", Label, _issues);
        }

        return true;
    }
}
