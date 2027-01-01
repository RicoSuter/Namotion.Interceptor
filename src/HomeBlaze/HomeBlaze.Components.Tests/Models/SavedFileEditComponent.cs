using HomeBlaze.Components.Abstractions;
using HomeBlaze.Components.Abstractions.Attributes;
using Microsoft.AspNetCore.Components;
using Namotion.Interceptor;

namespace HomeBlaze.Components.Tests.Models;

[SubjectComponent(SubjectComponentType.Edit, typeof(SavedFileSubject))]
public sealed class SavedFileEditComponent : ComponentBase, ISubjectEditComponent
{
    [Parameter]
    public IInterceptorSubject? Subject { get; set; }

    [Parameter]
    public bool IsCreating { get; set; }

    public bool IsValid => true;

    public bool IsDirty => false;

    public event Action<bool>? IsValidChanged { add { } remove { } }

    public event Action<bool>? IsDirtyChanged { add { } remove { } }

    public Task SaveAsync(CancellationToken cancellationToken)
    {
        ((SavedFileSubject)Subject!).Saved?.Invoke();
        return Task.CompletedTask;
    }
}
