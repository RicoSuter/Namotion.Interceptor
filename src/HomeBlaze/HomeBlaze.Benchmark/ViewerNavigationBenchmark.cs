using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using BenchmarkDotNet.Attributes;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Authorization;
using HomeBlaze.Components.Abstractions.Attributes;
using HomeBlaze.Components.Abstractions.Pages;
using HomeBlaze.Host.Services.Navigation;
using HomeBlaze.Services;
using HomeBlaze.Services.Components;
using HomeBlaze.Services.Lifecycle;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Interceptor;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Authorization;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Registry.Attributes;
using Namotion.Interceptor.Registry.Paths;
using Namotion.Interceptor.Tracking;
using Namotion.Interceptor.Tracking.Lifecycle;
using AuthorizationService = HomeBlaze.Authorization.AuthorizationService;
using AuthorizationSubject = HomeBlaze.Authorization.Authorization;

namespace HomeBlaze.Benchmark;

#pragma warning disable CS8618

/// <summary>
/// Filters the shared navigation tree for one person, as the menu and the top bar of every open tab each do on every
/// render: 312 pages in 12 folders, next to 9700 devices that lead to no page. The person is an administrator, or has a
/// role whose path rules hide every second page of each folder.
/// </summary>
[MemoryDiagnoser]
public class ViewerNavigationBenchmark
{
    private const int FolderCount = 12;
    private const int PageCount = 26;
    private const int HubCount = 100;
    private const int DeviceCount = 96;
    private const string RoleName = "half";

    private AuthorizationService _authorizationService;
    private NavigationTreeService _treeService;
    private ViewerNavigation _navigation;
    private NavigationBenchmarkFolder _root;
    private NavigationBenchmarkFolder _clients;

    [Params("Administrator", "HalfOfThePages")]
    public string Role { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        var context = InterceptorSubjectContext
            .Create()
            .WithFullPropertyTracking()
            .WithReadPropertyRecorder()
            .WithRegistry()
            .WithLifecycle()
            .WithService<ILifecycleHandler>(() => new MethodPropertyInitializer(), handler => handler is MethodPropertyInitializer)
            .WithService<IPropertyLifecycleHandler>(() => new PropertyAttributeInitializer(), handler => handler is PropertyAttributeInitializer);

        // Both observe the graph from its creation, in this order as in the application.
        var resolver = new SubjectPathResolver(context, () => _root);
        context.AddService<ISubjectPathResolver>(resolver);
        _authorizationService = new AuthorizationService(context, () => _root);

        var authorization = new AuthorizationSubject();
        _clients = new NavigationBenchmarkFolder();
        var children = new Dictionary<string, IInterceptorSubject>
        {
            ["Authorization"] = authorization,
            ["Clients"] = _clients,
            ["Devices"] = CreateFolder(HubCount, hub => $"Hub{hub}", _ => CreateFolder(DeviceCount, device => $"Device{device}", _ => new NavigationBenchmarkDevice()))
        };
        for (var folder = 0; folder < FolderCount; folder++)
        {
            var isTopBarFolder = folder < 2;
            children[$"Folder{folder}"] = CreateFolder(PageCount, page => page % 2 == 0 ? $"Open{page}" : $"Secret{page}", page => new NavigationBenchmarkPage
            {
                Title = $"Page {page}",
                PageLocation = isTopBarFolder && page < 2 ? NavigationLocation.AppBar : NavigationLocation.NavBar
            });
        }

        // Constructed with the context, the root attaches the graph to the registry, which keeps it.
        _root = new NavigationBenchmarkFolder(context) { Children = children };

        authorization.ReplaceRoles(
        [
            new AuthorizationRole
            {
                Name = RoleName,
                Includes = [BuiltInRoles.ReaderName],
                Deny = [new PermissionRule { Paths = ["*/Secret*/**"], Actions = [PermissionAction.Read] }]
            }
        ]);

        var isAdministrator = Role == "Administrator";
        var permissions = PrincipalPermissions.Create(
            _authorizationService, isAdministrator ? [] : [RoleName], PrincipalKind.Person, isAdministrator);
        if (permissions.Principal.Error is { } error)
        {
            throw new InvalidOperationException(error);
        }

        // Without timers no build runs in the background: a structure change below Clients would publish no tree anyway.
        var typeProvider = new TypeProvider().AddAssembly(typeof(ViewerNavigationBenchmark).Assembly);
        _treeService = new NavigationTreeService(new SubjectComponentRegistry(typeProvider), resolver, new TimeProviderWithoutTimers());
        _navigation = new ViewerNavigation(_treeService, permissions, NullLogger<ViewerNavigation>.Instance);

        var expectedPages = FolderCount * PageCount / (isAdministrator ? 1 : 2);
        if (CountPages(GetTree()) is var pages && pages != expectedPages)
        {
            throw new InvalidOperationException($"Expected {expectedPages} pages, found {pages}.");
        }
    }

    [GlobalCleanup]
    public void Cleanup()
    {
        _treeService.Dispose();
        _authorizationService.Dispose();
    }

    /// <summary>A render while the graph and the permissions are unchanged, such as a change of the address.</summary>
    [Benchmark]
    public NavigationTree GetTree() => _navigation.GetTree(_root);

    /// <summary>
    /// The first render of a person with these roles after a structure change elsewhere in the graph, which ends the
    /// remembered answers. Includes the change, see <see cref="ChangeStructure"/>.
    /// </summary>
    [Benchmark]
    public NavigationTree ChangeStructureAndGetTree()
    {
        ChangeStructure();
        return _navigation.GetTree(_root);
    }

    /// <summary>The structure change alone: one subject is replaced by another, as when browser tabs open and close.</summary>
    [Benchmark]
    public void ChangeStructure() =>
        _clients.Children = new Dictionary<string, IInterceptorSubject> { ["Client"] = new NavigationBenchmarkDevice() };

    private static NavigationBenchmarkFolder CreateFolder(
        int count, Func<int, string> getKey, Func<int, IInterceptorSubject> createChild)
    {
        var children = new Dictionary<string, IInterceptorSubject>();
        for (var index = 0; index < count; index++)
        {
            children[getKey(index)] = createChild(index);
        }

        return new NavigationBenchmarkFolder { Children = children };
    }

    private static int CountPages(NavigationTree tree)
    {
        var count = 0;
        foreach (var folder in tree.Items)
        {
            count += folder.Children.Length;
        }

        return count;
    }

    private sealed class TimeProviderWithoutTimers : TimeProvider
    {
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) => new Timer();

        private sealed class Timer : ITimer
        {
            public bool Change(TimeSpan dueTime, TimeSpan period) => true;

            public void Dispose()
            {
                // Nothing was started.
            }

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }
}

/// <summary>A folder that holds its children by name in an [InlinePaths] dictionary.</summary>
[InterceptorSubject]
public partial class NavigationBenchmarkFolder
{
    public NavigationBenchmarkFolder()
    {
        Children = new Dictionary<string, IInterceptorSubject>();
    }

    [InlinePaths]
    public partial Dictionary<string, IInterceptorSubject> Children { get; set; }
}

/// <summary>A device without a page.</summary>
[InterceptorSubject]
public partial class NavigationBenchmarkDevice
{
    [State]
    public partial double? Temperature { get; set; }
}

/// <summary>A page with the members of a page file.</summary>
[InterceptorSubject]
public partial class NavigationBenchmarkPage : ITitleProvider, IIconProvider, IPage
{
    public NavigationBenchmarkPage()
    {
        Children = new Dictionary<string, IInterceptorSubject>();
    }

    public partial string? Title { get; set; }

    public string? IconName => "Article";

    [Derived]
    public string? NavigationTitle => Title;

    [Derived]
    public string? NavigationIconName => IconName;

    public NavigationLocation PageLocation { get; init; }

    public AppBarAlignment AppBarAlignment => AppBarAlignment.Left;

    [InlinePaths]
    public partial Dictionary<string, IInterceptorSubject> Children { get; set; }

    public partial string? Content { get; set; }

    [State]
    public partial long FileSize { get; set; }

    [State]
    public partial DateTime LastModified { get; set; }
}

/// <summary>Makes <see cref="NavigationBenchmarkPage"/> a page.</summary>
[SubjectComponent(SubjectComponentType.Page, typeof(NavigationBenchmarkPage))]
public class NavigationBenchmarkPageComponent
{
}
