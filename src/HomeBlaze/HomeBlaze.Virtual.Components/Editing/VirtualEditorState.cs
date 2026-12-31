using System.Collections.Immutable;
using HomeBlaze.Abstractions;
using HomeBlaze.Services;
using HomeBlaze.Virtual.Validation;
using Namotion.Interceptor;

namespace HomeBlaze.Virtual.Components.Editing;

/// <summary>
/// What the editor of a subject with entries works on: the draft, the selection and the issues, and whether the draft is
/// valid and changed, as the edit component reports it to its host. The edit component of a subject type creates it and
/// cascades it to <see cref="VirtualEntriesEditor"/>. Used on the dispatcher of the components only.
/// </summary>
internal sealed class VirtualEditorState
{
    private readonly string? _ownPath;
    private readonly IReadOnlyDictionary<string, VirtualEntries> _otherSubjects;
    private readonly HttpSubjectDraft? _httpDraft;
    private bool _wasValid;

    // The messages of the entry asked for last by the field that shows them, until the issues or the entry change.
    private readonly string?[] _errors = new string?[Enum.GetValues<VirtualIssueField>().Length];
    private VirtualEntryDraft? _errorsEntry;
    private ImmutableArray<VirtualPropertyIssue> _errorsIssues;

    /// <param name="subject">The subject that is edited.</param>
    /// <param name="typeName">The name of the subject type in texts, such as "Virtual subject".</param>
    /// <param name="draft">The draft of the title and the entries.</param>
    /// <param name="resolver">The resolver of the paths of the subjects whose entries are checked for cycles.</param>
    /// <param name="httpDraft">The draft of an HTTP subject, whose sources are checked as well, or null.</param>
    public VirtualEditorState(
        IInterceptorSubject subject, string typeName, VirtualSubjectDraft draft, SubjectPathResolver resolver, HttpSubjectDraft? httpDraft = null)
    {
        Subject = subject;
        TypeName = typeName;
        Draft = draft;
        _httpDraft = httpDraft;
        _ownPath = resolver.GetPath(subject, PathStyle.Canonical);
        _otherSubjects = VirtualPropertyValidator.GetOtherSubjects(subject, resolver);
        Validate();
        _wasValid = IsValid;
    }

    public IInterceptorSubject Subject { get; }

    public string TypeName { get; }

    public VirtualSubjectDraft Draft { get; }

    /// <summary>
    /// The selected entry; null while the root, the subject itself, is selected. The draft adds to the root for a null
    /// selection.
    /// </summary>
    public VirtualEntryDraft? SelectedEntry { get; set; }

    /// <summary>The selected source of an HTTP subject, or null; selected independently of the entry.</summary>
    public HttpSourceDraft? SelectedSource { get; set; }

    /// <summary>The issues of the entries as of the last edit.</summary>
    public ImmutableArray<VirtualPropertyIssue> Issues { get; private set; } = [];

    /// <summary>The issues of the sources of an HTTP subject as of the last edit.</summary>
    public IReadOnlyDictionary<HttpSourceDraft, VirtualPropertyIssue> SourceIssues { get; private set; } = new Dictionary<HttpSourceDraft, VirtualPropertyIssue>();

    /// <summary>Whether the draft had no issue at the last edit; not checked on each read, as the host reads it on every input event.</summary>
    public bool IsValid => Issues.Length == 0 && SourceIssues.Count == 0;

    public bool IsDirty { get; private set; }

    /// <summary>Raised with the new value when <see cref="IsValid"/> changes, not on each check, as the host renders its save button again on each event.</summary>
    public event Action<bool>? IsValidChanged;

    public event Action<bool>? IsDirtyChanged;

    /// <summary>
    /// Gets the messages of the issues of an entry that the given field shows, or null when it shows none. An issue of a
    /// field that the editor does not show for the entry, or of the entry as a whole, shows at the name, so that each
    /// issue shows at exactly one field.
    /// </summary>
    public string? GetErrorText(VirtualEntryDraft entry, VirtualIssueField field)
    {
        if (!ReferenceEquals(entry, _errorsEntry) || Issues != _errorsIssues)
        {
            CollectErrors(entry);
        }

        return _errors[(int)field];
    }

    /// <summary>Gets the message of the issue of a source if it is about the given field, otherwise null.</summary>
    public string? GetErrorText(HttpSourceDraft source, VirtualIssueField field) =>
        SourceIssues.GetValueOrDefault(source) is { } issue && issue.Field == field ? issue.Message : null;

    // The field that shows an issue of the entry about the given field. Only the properties of a subject type with sources
    // show the fields of JSON, as the editor offers JSON only there.
    private VirtualIssueField GetShownField(VirtualEntryDraft entry, VirtualIssueField field) =>
        IsShown(entry, field, showsJson: Draft.Sources is not null && !entry.IsAttribute) ? field : VirtualIssueField.Name;

    private static bool IsShown(VirtualEntryDraft entry, VirtualIssueField field, bool showsJson) => field switch
    {
        VirtualIssueField.Name => true,
        VirtualIssueField.Kind or VirtualIssueField.DataType => entry.Kind is VirtualEntryKind.Expression or VirtualEntryKind.Binding or VirtualEntryKind.Json,
        VirtualIssueField.Value => IsValueShown(entry, showsJson),
        _ => showsJson && IsJsonFieldShown(entry, field)
    };

    private static bool IsValueShown(VirtualEntryDraft entry, bool showsJson) =>
        entry.Kind is VirtualEntryKind.Expression or VirtualEntryKind.Binding || (showsJson && entry.Kind is VirtualEntryKind.Json or VirtualEntryKind.Dictionary);

    private static bool IsJsonFieldShown(VirtualEntryDraft entry, VirtualIssueField field) => field switch
    {
        VirtualIssueField.Source => entry.Kind == VirtualEntryKind.Dictionary || (entry.Kind == VirtualEntryKind.Json && !entry.IsItemEntry),
        VirtualIssueField.Key => entry.Kind == VirtualEntryKind.Dictionary,
        VirtualIssueField.Aggregate => entry.Kind == VirtualEntryKind.Json,
        _ => false
    };

    private void CollectErrors(VirtualEntryDraft entry)
    {
        Array.Clear(_errors);
        _errorsEntry = entry;
        _errorsIssues = Issues;
        var path = entry.GetPath();
        foreach (var issue in Issues)
        {
            if (issue.Path == path)
            {
                var field = (int)GetShownField(entry, issue.Field);
                _errors[field] = _errors[field] is { } other ? other + " " + issue.Message : issue.Message;
            }
        }
    }

    /// <summary>Applies an edit to the draft and checks it again.</summary>
    public void Edit(Action edit)
    {
        edit();
        Validate();
        SetDirty(true);
    }

    /// <summary>Checks the draft again, after the JSON entries of an HTTP subject refer to the sources with their names.</summary>
    public void Validate()
    {
        _httpDraft?.BindSources();
        Issues = Draft.Validate(_ownPath, _otherSubjects);
        if (_httpDraft is not null)
        {
            SourceIssues = _httpDraft.ValidateSources();
        }

        var isValid = IsValid;
        if (isValid != _wasValid)
        {
            _wasValid = isValid;
            IsValidChanged?.Invoke(isValid);
        }
    }

    /// <summary>
    /// Checks the draft again and applies it when it is valid. Otherwise calls <paramref name="showIssues"/> and throws, so
    /// that the host shows the exception and keeps the dialog open instead of persisting an invalid draft.
    /// </summary>
    /// <param name="apply">Writes the draft to the subject.</param>
    /// <param name="showIssues">Renders the editor, so that it shows the issues.</param>
    /// <exception cref="InvalidOperationException">The draft is not valid.</exception>
    public void Save(Action apply, Action showIssues)
    {
        Validate();
        if (!IsValid)
        {
            showIssues();
            throw new InvalidOperationException("Fix the errors listed in the editor before saving.");
        }

        apply();
        SetDirty(false);
    }

    private void SetDirty(bool isDirty)
    {
        if (IsDirty != isDirty)
        {
            IsDirty = isDirty;
            IsDirtyChanged?.Invoke(isDirty);
        }
    }
}
