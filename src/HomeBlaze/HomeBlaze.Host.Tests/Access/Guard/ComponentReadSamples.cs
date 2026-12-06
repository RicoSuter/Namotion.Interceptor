using HomeBlaze.Authorization.Abstractions;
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

    public partial ISampleState? State { get; set; }

    public partial ISampleState[] States { get; set; }

    public partial Dictionary<string, ISampleState> StatesByName { get; set; }

    public SampleSubject()
    {
        Children = [];
        Items = [];
        States = [];
        StatesByName = [];
    }

    public string Describe() => $"{Name}: {Level}";
}

/// <summary>Components that read a <see cref="SampleSubject"/>, for the tests of <see cref="ComponentReadScanner"/>.</summary>
internal static class ComponentReadSamples
{
    internal abstract class SampleComponent : ComponentBase
    {
        [Parameter]
        public SampleSubject? Subject { get; set; }

        [Inject]
        protected IUserPermissions Permissions { get; set; } = null!;
    }

    internal sealed class CheckedReads : SampleComponent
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

            builder.AddContent(7, child is null ? null : Permissions.Read(child, static s => s.Name, "missing"));
            builder.AddContent(8, Permissions.Read(subject, static s => s.State, null)?.GetHashCode());
            builder.AddContent(9, Permissions.ReadSubjects(subject, static s => s.States).Count());
            builder.AddContent(10, Permissions.ReadSubjects(subject, static s => s.StatesByName).Count());
            _ = subject?.Name;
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
            if (Permissions.CanRead(Subject!, nameof(SampleSubject.Name)))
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

    internal sealed class ValueOfAnUncheckedChild : SampleComponent
    {
        protected override void BuildRenderTree(RenderTreeBuilder builder) =>
            builder.AddContent(0, Permissions.Read(Subject!.Child, static s => s.Name, null));
    }

    internal sealed class ValueOfAShownChild : SampleComponent
    {
        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            foreach (var item in Permissions.ReadSubjects(Subject, static s => s.Children))
            {
                builder.AddContent(0, item.Name);
            }
        }
    }

    internal sealed class ValueInTheFallback : SampleComponent
    {
        protected override void BuildRenderTree(RenderTreeBuilder builder) =>
            builder.AddContent(0, Permissions.Read(Subject, static s => s.Name, Subject!.Child?.Name));
    }

    internal sealed class CollectionOfAnInterface : SampleComponent
    {
        protected override void BuildRenderTree(RenderTreeBuilder builder) =>
            builder.AddContent(0, Permissions.Read(Subject, static s => s.States, []).Length);
    }

    internal sealed class DictionaryOfAnInterface : SampleComponent
    {
        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            if (Permissions.TryRead(Subject, static s => s.StatesByName, out var states))
            {
                builder.AddContent(0, states.Count);
            }
        }
    }

    // The source text of a getter is passed by hand only to show that the guard catches it.
#pragma warning disable S3236
    internal sealed class GetterTextOfAnotherProperty : SampleComponent
    {
        protected override void BuildRenderTree(RenderTreeBuilder builder) =>
            builder.AddContent(0, Permissions.Read(Subject, static s => s.Name, null, "s => s.Level"));
    }

    internal sealed class MethodGroupGetter : SampleComponent
    {
        protected override void BuildRenderTree(RenderTreeBuilder builder) =>
            builder.AddContent(0, Permissions.Read(Subject, GetName, null, "s => s.Name"));

        private static string? GetName(SampleSubject subject) => subject.Name;
    }

    internal sealed class MethodGroupGetterAlsoCalled : SampleComponent
    {
        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.AddContent(0, Permissions.Read(Subject, GetLevel, null, "s => s.Level"));
            builder.AddContent(1, GetLevel(Subject!));
        }

        private static int? GetLevel(SampleSubject subject) => subject.Level;
    }
#pragma warning restore S3236

    internal sealed class ChainedGetter : SampleComponent
    {
        protected override void BuildRenderTree(RenderTreeBuilder builder) =>
            builder.AddContent(0, Permissions.Read(Subject, static s => s.Child!.Name, null));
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

    internal sealed class CheckedHelperCalled : SampleComponent
    {
        protected override void BuildRenderTree(RenderTreeBuilder builder) => builder.AddContent(0, SampleCheckedHelper.Read(Subject!, Permissions));
    }

    internal sealed class UncheckedMethodOfACheckedHelperCalled : SampleComponent
    {
        protected override void BuildRenderTree(RenderTreeBuilder builder) => builder.AddContent(0, SampleCheckedHelper.ReadUnchecked(Subject!));
    }

    private static class SampleHelper
    {
        public static string? Format(SampleSubject subject) => subject.Name?.ToUpperInvariant();
    }
}

/// <summary>A helper whose code the tests of <see cref="ComponentReadScanner"/> do not follow, like a checked helper.</summary>
internal static class SampleCheckedHelper
{
    public static string? Read(SampleSubject subject, IUserPermissions permissions) => permissions.Read(subject, static s => s.Name, null);

    public static string? ReadUnchecked(SampleSubject subject) => subject.Name;
}
