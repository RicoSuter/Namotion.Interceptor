using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Components.Abstractions;
using MudBlazor;
using Namotion.Interceptor;

namespace HomeBlaze.Components.Operations;

/// <summary>
/// Runs the operations of subjects through the <see cref="OperationInvoker"/>.
/// </summary>
public sealed class SubjectOperationService : ISubjectOperationService
{
    private readonly IDialogService _dialogService;
    private readonly IServiceProvider _serviceProvider;
    private readonly IUserPermissions _permissions;

    public SubjectOperationService(IDialogService dialogService, IServiceProvider serviceProvider, IUserPermissions permissions)
    {
        _dialogService = dialogService;
        _serviceProvider = serviceProvider;
        _permissions = permissions;
    }

    /// <inheritdoc />
    public Task<PermittedOperationResult> InvokeAsync(
        IInterceptorSubject subject, string methodName, object?[]? arguments, CancellationToken cancellationToken) =>
        OperationInvoker.InvokeAsync(_dialogService, _serviceProvider, _permissions, subject, methodName, arguments, cancellationToken);
}
