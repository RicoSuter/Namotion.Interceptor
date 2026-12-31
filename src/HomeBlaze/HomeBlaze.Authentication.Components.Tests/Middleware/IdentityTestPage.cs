using HomeBlaze.Authentication.Components.Sessions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Rendering;

namespace HomeBlaze.Authentication.Components.Tests.Middleware;

/// <summary>
/// A page that shows who it is rendered for as <c>[name|roles|administrator]</c>, with an empty name for a visitor who is not
/// signed in.
/// </summary>
[Route(Path)]
[Route("/")]
public sealed class IdentityTestPage : ComponentBase
{
    public const string Path = "/test/identity";

    private string? _identity;

    [Inject]
    private UserStore UserStore { get; set; } = default!;

    [CascadingParameter]
    private Task<AuthenticationState> AuthenticationState { get; set; } = default!;

    protected override async Task OnParametersSetAsync()
    {
        var user = (await AuthenticationState).User;
        var inputs = UserIdentity.From(user).GetPolicyInputs(UserStore);
        _identity = $"[{user.Identity?.Name}|{string.Join(',', inputs.Roles)}|{inputs.IsAdministrator}]";
    }

    protected override void BuildRenderTree(RenderTreeBuilder builder) => builder.AddContent(0, _identity);
}
