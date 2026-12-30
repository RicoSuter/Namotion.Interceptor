using HomeBlaze.Components.Abstractions;
using HomeBlaze.Components.Abstractions.Attributes;
using HomeBlaze.Services.Components;
using MudBlazor;
using Namotion.Interceptor;

namespace HomeBlaze.Components.Dialogs;

/// <summary>
/// Edits a subject in the <see cref="SubjectEditDialog"/>.
/// </summary>
public sealed class SubjectEditService : ISubjectEditService
{
    private readonly IDialogService _dialogService;
    private readonly SubjectComponentRegistry _componentRegistry;

    public SubjectEditService(IDialogService dialogService, SubjectComponentRegistry componentRegistry)
    {
        _dialogService = dialogService;
        _componentRegistry = componentRegistry;
    }

    /// <inheritdoc />
    public async Task<bool> EditAsync(
        IInterceptorSubject subject, string? title = null, IReadOnlyDictionary<string, object?>? editorParameters = null)
    {
        var parameters = new DialogParameters<SubjectEditDialog>
        {
            { dialog => dialog.Subject, subject },
            { dialog => dialog.EditorParameters, editorParameters }
        };

        var options = new DialogOptions
        {
            MaxWidth = _componentRegistry.HasComponent(subject.GetType(), SubjectComponentType.Edit) ? MaxWidth.Large : MaxWidth.Small,
            FullWidth = true,
            CloseButton = true
        };

        var reference = await _dialogService.ShowAsync<SubjectEditDialog>(title ?? "Edit Subject", parameters, options);
        return await reference.Result is { Canceled: false };
    }
}
