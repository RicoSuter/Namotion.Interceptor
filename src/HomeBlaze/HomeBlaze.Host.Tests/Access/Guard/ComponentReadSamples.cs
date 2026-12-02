using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Components.Abstractions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Namotion.Interceptor;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Registry;

namespace HomeBlaze.Host.Tests.Access.Guard;

public interface ISampleState
{
    int? Level { get; }
}

[InterceptorSubject]
public partial class SampleSubject : ISampleState
{
    public partial string? Name { get; set; }

    public partial int? Level { get; set; }

    public partial bool IsOn { get; set; }

    public partial SampleSubject? Child { get; set; }

    public partial SampleSubject[] Children { get; set; }

    public partial Dictionary<string, SampleSubject> Items { get; set; }

    public SampleSubject()
    {
        Children = [];
        Items = [];
    }

    public string Describe() => $"{Name}: {Level}";
}

/// <summary>Components that read a <see cref="SampleSubject"/>, for the tests of <see cref="ComponentReadScanner"/>.</summary>
internal static class ComponentReadSamples
{
    internal abstract class SampleComponent : PermissionsComponentBase
    {
        [Parameter]
        public SampleSubject? Subject { get; set; }
    }

    internal sealed class CheckedReads : SampleComponent
    {
        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            if (Subject is not { } subject)
            {
                return;
            }

            var child = Shown(subject, nameof(SampleSubject.Child), subject.Child);
            builder.AddContent(0, Read(subject, nameof(SampleSubject.Name), subject.Name) ?? "missing");
            builder.AddContent(1, Read<bool>(subject, nameof(SampleSubject.IsOn), subject.IsOn) == true ? "on" : null);
            builder.AddContent(2, Read(child, nameof(SampleSubject.Level), child?.Level));
            builder.AddContent(3, child is null ? null : Read(child, nameof(SampleSubject.Name), child.Name));
            builder.AddContent(4, CountShown(Subject, nameof(SampleSubject.Children), Subject?.Children));
            builder.AddContent(5, subject is ISampleState state ? Read((IInterceptorSubject)state, nameof(ISampleState.Level), state.Level) : null);
            foreach (var item in Shown(subject, nameof(SampleSubject.Children), subject.Children.OrderBy(value => value.GetHashCode())) ?? [])
            {
                builder.AddContent(6, (RenderFragment)(content => content.AddContent(0, Read(item, nameof(SampleSubject.Name), item.Name))));
            }

            _ = subject.Name;
        }
    }

    internal sealed class CheckedPermissionReads : SampleComponent
    {
        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            var subject = Subject;
            var child = Permissions.Read(subject, static s => s.Child, null);
            builder.AddContent(0, Permissions.Read(subject, static s => s.Name, "missing"));
            builder.AddContent(1, Permissions.Read(child, static s => s.Level, null));
            builder.AddContent(2, Permissions.TryRead(subject, static s => s.IsOn, out var isOn) && isOn ? "on" : null);
            builder.AddContent(3, Permissions.Read((ISampleState?)subject, static state => state.Level, null));
            builder.AddContent(4, Permissions.ReadSubjects(subject, static s => s.Children).Count());
            foreach (var item in Permissions.ReadSubjects(subject, static s => s.Items))
            {
                builder.AddContent(5, (RenderFragment)(content => content.AddContent(0, Permissions.Read(item, s => s.Name, null))));
            }

            if (Permissions.TryReadSubjects(subject, static s => s.Children, out var children) &&
                Permissions.TryReadSubjects(subject, static s => s.Items, out var items))
            {
                builder.AddContent(6, children.Concat(items).Count());
            }
        }
    }

    internal sealed class RenderedValue : SampleComponent
    {
        protected override void BuildRenderTree(RenderTreeBuilder builder) => builder.AddContent(0, Subject!.Name);
    }

    internal sealed class ComputedValue : SampleComponent
    {
        protected override void BuildRenderTree(RenderTreeBuilder builder) => builder.AddContent(0, "Level " + (Subject!.Level + 1));
    }

    internal sealed class ValueInACondition : SampleComponent
    {
        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            if (Subject!.IsOn)
            {
                builder.AddContent(0, "on");
            }
        }
    }

    internal sealed class ValueInAPattern : SampleComponent
    {
        protected override void BuildRenderTree(RenderTreeBuilder builder) =>
            builder.AddContent(0, Subject is { Level: > 10 } ? "high" : "low");
    }

    internal sealed class ValueInALambda : SampleComponent
    {
        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            var subject = Subject!;
            builder.AddContent(0, (RenderFragment)(content => content.AddContent(0, subject.Name)));
        }
    }

    internal sealed class ValueInAnAsyncMethod : SampleComponent
    {
        private string? _name;

        protected override async Task OnParametersSetAsync()
        {
            await Task.Yield();
            _name = Subject!.Name;
        }

        protected override void BuildRenderTree(RenderTreeBuilder builder) => builder.AddContent(0, _name);
    }

    internal sealed class ValueGuardedByAnotherCheck : SampleComponent
    {
        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            if (Permissions.CanReadShown(Subject!, nameof(SampleSubject.Name)))
            {
                builder.AddContent(0, Subject!.Name);
            }
        }
    }

    internal sealed class ValueOfAnInterface : SampleComponent
    {
        protected override void BuildRenderTree(RenderTreeBuilder builder) =>
            builder.AddContent(0, ((ISampleState)Subject!).Level);
    }

    internal sealed class ValueOfARegisteredProperty : SampleComponent
    {
        protected override void BuildRenderTree(RenderTreeBuilder builder) =>
            builder.AddContent(0, Subject!.TryGetRegisteredProperty(nameof(SampleSubject.Name))?.GetValue());
    }

    internal sealed class MethodOfTheSubject : SampleComponent
    {
        protected override void BuildRenderTree(RenderTreeBuilder builder) => builder.AddContent(0, Subject!.Describe());
    }

    internal sealed class CheckOfAnotherProperty : SampleComponent
    {
        protected override void BuildRenderTree(RenderTreeBuilder builder) =>
            builder.AddContent(0, Read(Subject, nameof(SampleSubject.Level), Subject!.Name));
    }

    internal sealed class CheckOfAnotherSubject : SampleComponent
    {
        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            var child = Shown(Subject, nameof(SampleSubject.Child), Subject!.Child);
            builder.AddContent(0, Read(Subject, nameof(SampleSubject.Name), child?.Name));
        }
    }

    internal sealed class ValueOfAnUncheckedChild : SampleComponent
    {
        protected override void BuildRenderTree(RenderTreeBuilder builder) =>
            builder.AddContent(0, Read(Subject!.Child, nameof(SampleSubject.Name), Subject.Child?.Name));
    }

    internal sealed class ChildInRead : SampleComponent
    {
        protected override void BuildRenderTree(RenderTreeBuilder builder) =>
            builder.AddComponentParameter(0, nameof(Subject), Read(Subject, nameof(SampleSubject.Child), Subject!.Child));
    }

    internal sealed class ValueInTheFallback : SampleComponent
    {
        protected override void BuildRenderTree(RenderTreeBuilder builder) =>
            builder.AddContent(0, Permissions.Read(Subject, static s => s.Name, Subject!.Child?.Name));
    }

    internal sealed class GetterInvoked : SampleComponent
    {
        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            Func<SampleSubject, string?> getter = s => s.Name;
            builder.AddContent(0, getter(Subject!));
        }
    }

    internal sealed class GetterPassedToAnotherMethod : SampleComponent
    {
        protected override void BuildRenderTree(RenderTreeBuilder builder) => builder.AddContent(0, Get(Subject!, static s => s.Name));

        private static string? Get(SampleSubject subject, Func<SampleSubject, string?> getter) => getter(subject);
    }

    internal sealed class GetterAlsoInvoked : SampleComponent
    {
        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            Func<SampleSubject, int?> getter = static s => s.Level;
            builder.AddContent(0, Permissions.Read(Subject, getter, null));
            builder.AddContent(1, getter(Subject!));
        }
    }

    internal sealed class CapturingLambdaInvoked : SampleComponent
    {
        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            var subject = Subject!;
            Func<string?> name = () => subject.Name;
            builder.AddContent(0, name());
        }
    }

    internal sealed class ValueInAHelperClass : SampleComponent
    {
        protected override void BuildRenderTree(RenderTreeBuilder builder) => builder.AddContent(0, SampleHelper.Format(Subject!));
    }

    internal sealed class ValueInAChildComponent : SampleComponent
    {
        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenComponent<RenderedValue>(0);
            builder.AddComponentParameter(1, nameof(Subject), Subject);
            builder.CloseComponent();
        }
    }

    internal sealed class ValueInABaseClass : BaseClass;

    internal abstract class BaseClass : SampleComponent
    {
        protected override void BuildRenderTree(RenderTreeBuilder builder) => builder.AddContent(0, Subject!.Name);
    }

    private static class SampleHelper
    {
        public static string? Format(SampleSubject subject) => subject.Name?.ToUpperInvariant();
    }
}
