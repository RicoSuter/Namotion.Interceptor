using System.Reactive.Concurrency;
using HomeBlaze.Abstractions;
using HomeBlaze.Components;
using HomeBlaze.Storage.Files;
using Microsoft.Extensions.DependencyInjection;
using Namotion.Interceptor;
using Namotion.Interceptor.Tracking;

namespace HomeBlaze.Storage.Tests.Pages;

/// <summary>Builds pages with calculated values, finds their blocks and follows what they publish.</summary>
internal static class CalculatedValuePages
{
    public const string TypeName = "HomeBlaze.Components.CalculatedValue";

    public static readonly string Namespace = typeof(TestMeter).Namespace!;

    public static readonly string Meters = $"""
        :: {Namespace}.TestMeter#a Power=1200
        ::

        :: {Namespace}.TestMeter#b Power=300 IsOn=true
        ::

        """;

    public static string Calculate(string name, string expression, string arguments = "") =>
        $"""
        :: {TypeName}#{name} Expression="{expression}" {arguments}
        ::

        """;

    /// <summary>The block of a <see cref="TestRelay"/>, whose <c>name/Output</c> repeats the value at a path.</summary>
    public static string Relay(string name, string path) => $":: {Namespace}.TestRelay#{name} Path={path}\n::\n";

    public static Task<MarkdownPageFixture> CreateFixtureAsync() => MarkdownPageFixture.CreateWithWidgetsAndSamplesAsync();

    public static async Task<MarkdownFile> AddPageAsync(params string[] parts) =>
        await (await CreateFixtureAsync()).AddPageAsync("page.md", string.Join("\n", parts));

    public static T Find<T>(MarkdownFile page, string name) => (T)((IPathScope)page).TryGetNamedSubject(name)!;

    public static CalculatedValue FindValue(MarkdownFile page, string name) => Find<CalculatedValue>(page, name);

    public static IDisposable Subscribe(MarkdownPageFixture fixture, CalculatedValue value, List<object?> published) =>
        fixture.Services.GetRequiredService<IInterceptorSubjectContext>()
            .GetPropertyChangeObservable(ImmediateScheduler.Instance)
            .Subscribe(change =>
            {
                if (ReferenceEquals(change.Property.Subject, value) && change.Property.Name == nameof(CalculatedValue.Value))
                {
                    lock (published)
                    {
                        published.Add(change.GetNewValue<object?>());
                    }
                }
            });
}
