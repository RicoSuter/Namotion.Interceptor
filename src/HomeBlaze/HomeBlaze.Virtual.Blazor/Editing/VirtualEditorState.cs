using System.Collections.Immutable;
using HomeBlaze.Abstractions;
using HomeBlaze.Services;
using HomeBlaze.Virtual.Validation;
using Namotion.Interceptor;

namespace HomeBlaze.Virtual.Blazor.Editing;

/// <summary>
/// What the editor of a subject with entries works on: the draft, the selection and the issues, and whether the draft is
/// valid and changed, as the edit component reports it to its host. The edit component of a subject type creates it and
/// cascades it to <see cref="VirtualEntriesEditor"/>. Used on the dispatcher of the components only.
/// </summary>
internal sealed class VirtualEditorState
{
    /// <summary>The message of the exception that a save of an invalid draft throws.</summary>
    public const string InvalidMessage = "Fix the errors listed in the editor before saving.";

    private readonly string? _ownPath;
    private readonly IReadOnlyDictionary<string, VirtualEntries> _otherSubjects;
    private readonly HttpSubjectDraft? _httpDraft;
    private bool _wasValid;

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
    public IReadOnlyDictionary<HttpSourceDraft, string> SourceIssues { get; private set; } = new Dictionary<HttpSourceDraft, string>();

    /// <summary>Whether the draft had no issue at the last edit; not checked on each read, as the host reads it on every input event.</summary>
    public bool IsValid => Issues.Length == 0 && SourceIssues.Count == 0;

    public bool IsDirty { get; private set; }

    /// <summary>Raised with the new value when <see cref="IsValid"/> changes, not on each check, as the host renders its save button again on each event.</summary>
    public event Action<bool>? IsValidChanged;

    public event Action<bool>? IsDirtyChanged;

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
            throw new InvalidOperationException(InvalidMessage);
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
