using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Components.Dialogs;
using HomeBlaze.Storage.Abstractions;
using MudBlazor;
using Namotion.Interceptor;

namespace HomeBlaze.Storage.Components;

public class BlazorSubjectSetupService : ISubjectSetupService
{
    private readonly IDialogService _dialogService;

    public BlazorSubjectSetupService(IDialogService dialogService)
    {
        _dialogService = dialogService;
    }

    public Task CreateSubjectsAsync(
        IStorageContainer target,
        Func<CreateSubjectResult, CancellationToken, Task> addSubjectAsync,
        CancellationToken cancellationToken)
    {
        // The Create operation of the folder requires administration, which creating the subject in the folder is.
        return SubjectSetupDialog.ShowAsync(_dialogService, new SubjectSetupOptions
        {
            NameField = new SubjectNameOptions("File name", FileExtensions.Json, target.ChildNames),
            AdministerMember = (target as IInterceptorSubject)?.TryGetMethodMember(nameof(VirtualFolder.CreateAsync)),
            OnCreatedAsync = result => addSubjectAsync(result, cancellationToken)
        });
    }
}
