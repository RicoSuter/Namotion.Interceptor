using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Components;
using HomeBlaze.Components.Abstractions.Access;
using HomeBlaze.Components.Dialogs;
using HomeBlaze.Services;
using HomeBlaze.Storage.Components.Models;
using HomeBlaze.Storage.Files;
using HomeBlaze.Storage.Internal;
using HomeBlaze.Storage.Pages;
using Microsoft.Extensions.Logging;
using MudBlazor;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry.Abstractions;

namespace HomeBlaze.Storage.Components.Files;

/// <summary>
/// Changes the blocks of a markdown page that is edited inline, with the dialogs that ask for them. Every change requires
/// that the viewer may administer the file, see <see cref="EditPermissions.CanAdministerFileContent"/>, checked again right
/// before every write, so that a cleared administrator setting stops an open editor; without it the editor offers no
/// action and refuses every edit.
/// </summary>
internal sealed class MarkdownPageStructureEditor : PageStructureEditor
{
    private const string ChangedWhileAskingMessage = "The page changed while the dialog was open. Try again.";
    private const string TextChangedWhileEditingMessage =
        "The text changed since you opened it. Copy your text, close the dialog and open the text again.";
    private const string PageChangedWhileCreatingMessage =
        "The page changed since you opened the dialog. Copy your text, close the dialog and try again.";
    internal const string MovedBlockMessage = "The block moved. Select it again.";

    private readonly MarkdownFile _file;
    private readonly WidgetSelection _selection;
    private readonly SubjectComponent _pageComponent;
    private readonly IDialogService _dialogService;
    private readonly ISnackbar _snackbar;
    private readonly SubjectFactory _subjectFactory;
    private readonly ILogger _logger;
    private readonly IUserPermissions _permissions;
    private readonly Func<bool> _isDarkMode;

    public MarkdownPageStructureEditor(
        MarkdownFile file,
        WidgetSelection selection,
        SubjectComponent pageComponent,
        ISubjectRevealTarget? sourceEditor,
        IDialogService dialogService,
        ISnackbar snackbar,
        SubjectFactory subjectFactory,
        ILogger logger,
        IUserPermissions permissions,
        Func<bool> isDarkMode)
    {
        SourceEditor = sourceEditor;
        _file = file;
        _selection = selection;
        _pageComponent = pageComponent;
        _dialogService = dialogService;
        _snackbar = snackbar;
        _subjectFactory = subjectFactory;
        _logger = logger;
        _permissions = permissions;
        _isDarkMode = isDarkMode;
    }

    /// <summary>Gets the page whose blocks this editor changes.</summary>
    public MarkdownFile File => _file;

    /// <summary>Gets the selection that the editor sets after an edit.</summary>
    public WidgetSelection Selection => _selection;

    /// <summary>Gets the widget of the page, inside which the editor finds the widget to select.</summary>
    public SubjectComponent PageComponent => _pageComponent;

    /// <summary>Gets the page, which switches to an editor of its source to show the lines of a block, or null.</summary>
    public ISubjectRevealTarget? SourceEditor { get; }

    private bool CanChangePage => _permissions.CanAdministerFileContent(_file);

    public override PageBlockActions GetActions(IInterceptorSubject subject)
    {
        if (!CanChangePage)
        {
            return default;
        }

        var actions = _file.GetBlockActions(subject);
        return new PageBlockActions(
            actions.CanDelete,
            actions.CanMoveUp,
            actions.CanMoveDown,
            CanEditText: subject is HtmlSegment && actions.CanDelete,
            CanEditInSource: subject is HtmlSegment { Start: HtmlSegmentStart.Source } && SourceEditor is not null);
    }

    public override Task EditInSourceAsync(IInterceptorSubject subject)
    {
        if (subject is not HtmlSegment { Start: HtmlSegmentStart.Source } segment || SourceEditor is not { } sourceEditor)
        {
            return Task.CompletedTask;
        }

        // A block that the page no longer has, such as one that a reload replaced, keeps Inline mode, where the block can be
        // selected again; the Split mode would show no lines and has nothing to select.
        if (_file.GetTextBlockLines(segment) is null)
        {
            _snackbar.Add(MovedBlockMessage, Severity.Warning);
            return Task.CompletedTask;
        }

        return sourceEditor.RevealAsync(subject);
    }

    // The bar renders again after every reload, as GetAddSlots reads the children of the page, and every add checks the page again.
    public override IReadOnlyList<PageAddTarget> GetAddTargets(IInterceptorSubject owner)
    {
        var slots = CanChangePage ? _file.GetAddSlots(owner) : [];
        if (slots.Count == 0)
        {
            return [];
        }

        var result = new PageAddTarget[slots.Count];
        for (var index = 0; index < slots.Count; index++)
        {
            var slot = slots[index];
            var kind = slot.Kind switch
            {
                MarkdownAddSlotKind.DefaultContent => PageAddTargetKind.DefaultContent,
                MarkdownAddSlotKind.NamedContent => PageAddTargetKind.NamedContent,
                MarkdownAddSlotKind.ContentItem => PageAddTargetKind.ContentItem,
                _ => PageAddTargetKind.ConfiguredItem
            };
            result[index] = new PageAddTarget(kind, slot.Name, slot.ItemType);
        }

        return result;
    }

    public override string? GetBlockName(IInterceptorSubject subject) => _file.GetBlockName(subject);

    public override bool CanInsertInto(IInterceptorSubject content) => CanChangePage && _file.IsContentOfPage(content);

    public override async Task DeleteAsync(IInterceptorSubject subject)
    {
        if (!CanDelete(subject))
        {
            return;
        }

        var selectsResult = SelectsResultOfRemoval(subject);
        if (subject is HtmlSegment segment)
        {
            if (_file.GetTextBlockText(segment) is not { } text)
            {
                return;
            }

            var isConfirmed = await _dialogService.ShowMessageBoxAsync("Delete text", "Delete this text?", yesText: "Delete", cancelText: "Cancel");
            if (isConfirmed == true && CanDelete(subject))
            {
                await RunAsync(() => _file.ReplaceTextBlockAsync(segment, text, string.Empty, CancellationToken.None), selectsResult: selectsResult);
            }

            return;
        }

        var actions = _file.GetBlockActions(subject);
        if (!actions.CanDelete)
        {
            return;
        }

        var name = _file.GetBlockName(subject) ?? SubjectTypeCatalog.Describe(subject.GetType()).DisplayName;
        var message = actions.ContainedBlockCount switch
        {
            0 => $"Delete {name}?",
            1 => $"Delete {name} and the block inside it?",
            var count => $"Delete {name} and the {count} blocks inside it?"
        };

        var content = _file.Content;
        var confirmed = await _dialogService.ShowMessageBoxAsync("Delete block", message, yesText: "Delete", cancelText: "Cancel");
        if (confirmed == true && CanDelete(subject) && IsUnchangedSince(content))
        {
            await RunAsync(() => _file.DeleteBlockAsync(subject, CancellationToken.None), selectsResult: selectsResult);
        }
    }

    // Deleting a block changes the page and the member that holds the subject of the block. Text is only part of the page:
    // no member holds its segment, which is not in the object graph.
    private bool CanDelete(IInterceptorSubject subject) =>
        IsAllowedOrRefused(CanChangePage && (subject is HtmlSegment || _permissions.CanAdministerHoldingMembers(subject)));

    // Checked before a dialog opens, so that nothing is asked for that cannot be saved; RunAsync checks again before the write.
    private bool IsAllowedOrRefused(bool isAllowed)
    {
        if (!isAllowed)
        {
            _snackbar.Add(AccessDeniedTexts.Administer, Severity.Error);
        }

        return isAllowed;
    }

    public override async Task MoveAsync(IInterceptorSubject subject, int direction) =>
        await RunAsync(() => _file.MoveBlockAsync(subject, direction, CancellationToken.None));

    public override Task InsertWidgetAsync(IInterceptorSubject content, IInterceptorSubject? before) =>
        CreateWidgetAsync((widget, name) => _file.InsertWidgetAsync(content, before, widget, name, CancellationToken.None));

    public override Task AddWidgetAsync(IInterceptorSubject owner, PageAddTarget target) =>
        CreateWidgetAsync((widget, name) => _file.AddWidgetToSlotAsync(owner, target.SlotName, widget, name, CancellationToken.None));

    public override Task AddTextAsync(IInterceptorSubject owner, PageAddTarget target) =>
        CreateTextAsync(
            target.AddTextName ?? "Add text",
            text => _file.AddTextToSlotAsync(owner, target.SlotName, text, CancellationToken.None));

    public override async Task AddListItemAsync(IInterceptorSubject owner, PageAddTarget target)
    {
        if (target is not { SlotName: { } slotName, ItemType: { } itemType } || !IsAllowedOrRefused(CanChangePage))
        {
            return;
        }

        var pageContent = _file.Content;
        var result = await SubjectSetupDialog.ShowAsync(_dialogService, new SubjectSetupOptions { Type = itemType, AdministerMember = HoldingMember });
        if (result is null)
        {
            return;
        }

        try
        {
            if (IsUnchangedSince(pageContent))
            {
                await RunAsync(() => _file.AddSlotItemAsync(owner, slotName, result.Subject, CancellationToken.None));
            }
        }
        finally
        {
            _subjectFactory.DiscardSubject(result.Subject);
        }
    }

    public override async Task EditTextAsync(IInterceptorSubject subject)
    {
        if (subject is not HtmlSegment segment || _file.GetTextBlockText(segment) is not { } text || !IsAllowedOrRefused(CanChangePage))
        {
            return;
        }

        await MarkdownTextDialog.ShowAsync(
            _dialogService,
            "Edit text",
            text,
            _isDarkMode(),
            MarkdownBlockNames.GetUsedNames(_file.Content ?? string.Empty),
            async newText =>
            {
                // Text saved as it was opened is not written: the write would still change the block, such as the indentation
                // of a lazy line.
                if (string.Equals(newText.Replace("\r\n", "\n"), text.Replace("\r\n", "\n"), StringComparison.Ordinal))
                {
                    return null;
                }

                var result = await RunAsync(
                    () => _file.ReplaceTextBlockAsync(segment, text, newText, CancellationToken.None),
                    reportsInSnackbar: false,
                    selectsResult: !string.IsNullOrWhiteSpace(newText) || SelectsResultOfRemoval(segment));

                // The dialog keeps what was typed, but a save of it is refused again once the text changed, so the message
                // says how to get it into the page.
                return result.IsWritten || _file.GetTextBlockText(segment) == text
                    ? result.Refusal
                    : TextChangedWhileEditingMessage;
            },
            HoldingMember);
    }

    // Whether the item that takes the place of the removed block of the subject takes the selection and the focus: on the page,
    // so that the keyboard does not start over at the top. A block inside another one leaves them to the block around it,
    // see WidgetSelection.Remove.
    private bool SelectsResultOfRemoval(IInterceptorSubject subject) =>
        _selection.Selected is not { SelectableAncestor: not null } selected || !ReferenceEquals(selected.Subject, subject);

    public override bool CanInsertText(IInterceptorSubject content, IInterceptorSubject? before) =>
        CanChangePage && _file.CanInsertTextAt(content, before);

    public override Task InsertTextAsync(IInterceptorSubject content, IInterceptorSubject? before) =>
        CreateTextAsync(
            "Insert text",
            text => _file.InsertTextAsync(content, before, text, CancellationToken.None));

    // Asks for a widget and its name, and writes it unless the page changed while the dialog was open.
    private async Task CreateWidgetAsync(Func<IInterceptorSubject, string?, Task<MarkdownEditResult>> write)
    {
        if (!IsAllowedOrRefused(CanChangePage))
        {
            return;
        }

        var pageContent = _file.Content;
        var result = await SubjectSetupDialog.ShowAsync(_dialogService, new SubjectSetupOptions
        {
            NameField = MarkdownBlockNames.CreateNameOptions(pageContent ?? string.Empty),
            AdministerMember = HoldingMember
        });

        if (result is null)
        {
            return;
        }

        // Only the text of the subject goes into the page, and the reload creates the instance that lives on.
        try
        {
            if (IsUnchangedSince(pageContent))
            {
                await RunAsync(() => write(result.Subject, result.Name));
            }
        }
        finally
        {
            _subjectFactory.DiscardSubject(result.Subject);
        }
    }

    // Asks for new text in an empty dialog, which shows a refusal and keeps the text. Create in the dialog writes a widget at
    // the top level of the text, and the save raises its fence to the depth of the content.
    private async Task CreateTextAsync(string title, Func<string, Task<MarkdownEditResult>> write)
    {
        if (!IsAllowedOrRefused(CanChangePage))
        {
            return;
        }

        var pageContent = _file.Content;
        await MarkdownTextDialog.ShowAsync(
            _dialogService,
            title,
            string.Empty,
            _isDarkMode(),
            MarkdownBlockNames.GetUsedNames(pageContent ?? string.Empty),
            async text =>
            {
                // The place was chosen in the page as it was, and every later save is refused as well, so the message says
                // how to get the text into the page.
                if (!string.Equals(pageContent, _file.Content, StringComparison.Ordinal))
                {
                    return PageChangedWhileCreatingMessage;
                }

                var result = await RunAsync(() => write(text), reportsInSnackbar: false);
                return result.Refusal;
            },
            HoldingMember);
    }

    // A widget configured in a dialog goes into the page, so creating it is a write of the file.
    private RegisteredSubjectProperty? HoldingMember => EditPermissions.TryGetHoldingMember(_file);

    // A dialog asked about the blocks as they were. A reload while it was open can have given an unnamed subject another
    // block, so the edit would hit a block the user did not choose. The same text means the same blocks.
    private bool IsUnchangedSince(string? content)
    {
        if (string.Equals(content, _file.Content, StringComparison.Ordinal))
        {
            return true;
        }

        _snackbar.Add(ChangedWhileAskingMessage, Severity.Warning);
        return false;
    }

    // A write that the storage cannot make must not end the circuit: a file that another process holds open or that
    // may not be written, a storage that does not answer in time (a TimeoutException) or that is not connected (an
    // InvalidOperationException, the base of the internal refusal of the storage), which is then the refusal of the result.
    // A caller that shows the refusal itself, such as a dialog, passes false for reportsInSnackbar, and one that leaves the
    // selection where it is false for selectsResult.
    private async Task<MarkdownEditResult> RunAsync(
        Func<Task<MarkdownEditResult>> edit, bool reportsInSnackbar = true, bool selectsResult = true)
    {
        // Checked right before the write: the roles may have changed while a dialog was open.
        if (!CanChangePage)
        {
            if (reportsInSnackbar)
            {
                _snackbar.Add(AccessDeniedTexts.Administer, Severity.Error);
            }

            return MarkdownEditResult.Refused(AccessDeniedTexts.Administer);
        }

        MarkdownEditResult result;
        try
        {
            result = await edit();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or TimeoutException or InvalidOperationException)
        {
            _logger.Log(
                IsStorageFailure(exception) ? LogLevel.Warning : LogLevel.Error,
                exception,
                "The structure edit of the page {Path} could not be saved",
                _file.FullPath);
            var failure = $"The page could not be saved. {exception.Message}";
            if (reportsInSnackbar)
            {
                _snackbar.Add(failure, Severity.Error);
            }

            return MarkdownEditResult.Refused(failure);
        }

        if (!result.IsWritten)
        {
            if (reportsInSnackbar)
            {
                _snackbar.Add($"The page was not changed. {result.Refusal}", Severity.Warning);
            }
        }
        else if (selectsResult && result.Subject is { } subject)
        {
            _selection.SelectSubject(subject, _pageComponent);
        }

        return result;
    }

    // The refusal and the timeout of the storage are internal types of its assembly. Any other invalid operation or
    // timeout is a defect, such as an edit called from within a write of the page.
    private static bool IsStorageFailure(Exception exception) =>
        exception is IOException or UnauthorizedAccessException ||
        exception.GetType().Assembly == typeof(MarkdownFile).Assembly;
}
