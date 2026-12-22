using HomeBlaze.Components.Abstractions.Pages;
using Namotion.Interceptor;

namespace HomeBlaze.Host.Services.Navigation.Building;

/// <summary>
/// What an entry of the navigation tree shows in one build besides its children, with the node of its subject in the
/// <see cref="NavigationStructure"/> and its key for the parent's child order.
/// </summary>
internal readonly record struct NavigationCandidate(
    int Node,
    string Key,
    IInterceptorSubject Subject,
    string Title,
    string Icon,
    string Path,
    bool IsPage,
    bool IsFolder,
    bool HasNavigationBarPages,
    NavigationLocation Location,
    AppBarAlignment Alignment);
