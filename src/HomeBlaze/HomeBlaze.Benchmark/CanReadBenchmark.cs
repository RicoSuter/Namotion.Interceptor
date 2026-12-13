using System;
using System.Collections.Generic;
using BenchmarkDotNet.Attributes;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Authorization;
using HomeBlaze.Services;
using HomeBlaze.Services.Lifecycle;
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
/// Asks whether each subject of a folder tree of 3906 subjects (five children per folder, five levels below /Home) is
/// readable for a person, as a navigation menu or a property panel does on every render: as an administrator, and with
/// a role that reads the subject-holding properties everywhere, every member below /Home/F0 and nothing below /Home/F1,
/// whose path rules make every member check enumerate the paths of its subject. Also resolves a path in that tree for
/// the person.
/// </summary>
[MemoryDiagnoser]
public class CanReadBenchmark
{
    private const int ChildCount = 5;
    private const int Depth = 5;
    private const string ScopedRoleName = "scoped";
    private const string PropertyPath = "/Home/F0/F1/F2/F3/Title";

    private AuthorizationService _authorizationService;
    private IReadOnlyCollection<string> _roles;
    private bool _isAdministrator;
    private PrincipalPermissions _permissions;
    private RegisteredSubject[] _subjects;
    private ShowFolder _root;
    private SubjectPathResolver _resolver;

    [Params("Administrator", "PathScoped")]
    public string Role { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        var context = InterceptorSubjectContext
            .Create()
            .WithFullPropertyTracking()
            .WithRegistry()
            .WithLifecycle()
            .WithService<ILifecycleHandler>(() => new MethodPropertyInitializer(), handler => handler is MethodPropertyInitializer)
            .WithService<IPropertyLifecycleHandler>(() => new PropertyAttributeInitializer(), handler => handler is PropertyAttributeInitializer);

        // Observes the graph from its creation, so it is created before the subjects.
        _authorizationService = new AuthorizationService(context, () => _root);

        var authorization = new AuthorizationSubject();
        var subjects = new List<ShowFolder>();
        var home = CreateFolder(Depth, subjects);
        // Constructed with the context, the root attaches the graph to the registry, which keeps it.
        _root = new ShowFolder(context)
        {
            Children = new Dictionary<string, IInterceptorSubject> { ["Authorization"] = authorization, ["Home"] = home }
        };
        _resolver = new SubjectPathResolver(context, () => _root);

        authorization.ReplaceRoles(
        [
            new AuthorizationRole
            {
                Name = ScopedRoleName,
                Allow =
                [
                    new PermissionRule { Tags = [MemberTags.Subjects], Actions = [PermissionAction.Read] },
                    new PermissionRule { Paths = ["Home/F0/**"], Actions = [PermissionAction.Read] }
                ],
                Deny = [new PermissionRule { Paths = ["Home/F1/**"], Actions = [PermissionAction.Read] }]
            }
        ]);

        _isAdministrator = Role == "Administrator";
        _roles = _isAdministrator ? [] : [ScopedRoleName];
        _permissions = PrincipalPermissions.Create(_authorizationService, _roles, PrincipalKind.Person, _isAdministrator);
        if (_permissions.Principal.Error is { } error)
        {
            throw new InvalidOperationException(error);
        }

        _subjects = subjects.ConvertAll(folder => folder.TryGetRegisteredSubject()!).ToArray();
        if (_subjects.Length != 3906)
        {
            throw new InvalidOperationException($"Expected 3906 subjects, found {_subjects.Length}.");
        }

        // The role hides /Home/F1 and the 780 subjects below it. Counting with the kept permissions fills their memo.
        var expectedReadable = _isAdministrator ? 3906 : 3906 - 781;
        if (CountReadable(_permissions) is var readable && readable != expectedReadable)
        {
            throw new InvalidOperationException($"Expected {expectedReadable} readable subjects, found {readable}.");
        }

        if (ResolveReadableProperty() is null)
        {
            throw new InvalidOperationException($"Expected {PropertyPath} to resolve for the person.");
        }
    }

    [GlobalCleanup]
    public void Cleanup() => _authorizationService.Dispose();

    /// <summary>Every subject, with the permissions of the person kept, as a render that follows another render.</summary>
    [Benchmark]
    public int CanReadEverySubject() => CountReadable(_permissions);

    /// <summary>
    /// Every subject, with new permissions that replace the kept ones, as the first render after the roles of the person
    /// changed; it fills a memo as the first render after a change of the graph does.
    /// </summary>
    [Benchmark]
    public int CanReadEverySubjectWithNewDecisions() =>
        CountReadable(new PrincipalPermissions(_authorizationService, _authorizationService.GetPrincipal(_roles, PrincipalKind.Person, _isAdministrator)));

    /// <summary>
    /// The property of a page expression, as every render of a page with an unchanged graph: the path is in the cache of
    /// the resolver, and the members it reads through are checked for the person.
    /// </summary>
    [Benchmark]
    public RegisteredSubjectProperty? ResolveReadableProperty() => _resolver.ResolveReadableProperty(PropertyPath, _root, _permissions);

    private int CountReadable(PrincipalPermissions permissions)
    {
        var readable = 0;
        foreach (var subject in _subjects)
        {
            if (permissions.CanRead(subject))
            {
                readable++;
            }
        }

        return readable;
    }

    private static ShowFolder CreateFolder(int levelsBelow, List<ShowFolder> subjects)
    {
        var folder = new ShowFolder { Title = "Folder" };
        subjects.Add(folder);
        if (levelsBelow > 0)
        {
            var children = new Dictionary<string, IInterceptorSubject>();
            for (var index = 0; index < ChildCount; index++)
            {
                children[$"F{index}"] = CreateFolder(levelsBelow - 1, subjects);
            }

            folder.Children = children;
        }

        return folder;
    }
}

/// <summary>A folder with a state value that holds its children by name in an [InlinePaths] dictionary.</summary>
[InterceptorSubject]
public partial class ShowFolder
{
    public ShowFolder()
    {
        Children = new Dictionary<string, IInterceptorSubject>();
    }

    [InlinePaths]
    public partial Dictionary<string, IInterceptorSubject> Children { get; set; }

    [State]
    public partial string? Title { get; set; }
}
