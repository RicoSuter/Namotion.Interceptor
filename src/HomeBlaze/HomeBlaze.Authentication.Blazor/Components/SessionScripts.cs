using Microsoft.JSInterop;

namespace HomeBlaze.Authentication.Blazor.Components;

/// <summary>Loads the scripts that run in a page while a person is signed in.</summary>
internal static class SessionScripts
{
    /// <summary>
    /// The script of <see cref="SignOutForm"/>, which signs out with its forms and then reloads the other tabs of the
    /// browser, and reloads this tab when another one signs out, so that no circuit keeps the session of the browser.
    /// </summary>
    internal const string SignOutModulePath = "./_content/HomeBlaze.Authentication.Blazor/Components/SignOutForm.razor.js";

    /// <summary>
    /// The script of <see cref="UserMenu"/>, which requests <see cref="AccountEndpoints.KeepAlivePath"/> once an hour
    /// while the page is open, so that the sliding expiration renews the session cookie, which the circuit cannot.
    /// </summary>
    internal const string KeepAliveModulePath = "./_content/HomeBlaze.Authentication.Blazor/Components/UserMenu.razor.js";

    /// <summary>Loads the script at <see cref="SignOutModulePath"/>; loading it again does nothing.</summary>
    public static Task LoadSignOutAsync(IJSRuntime jsRuntime) => LoadAsync(jsRuntime, SignOutModulePath);

    /// <summary>Loads the script at <see cref="KeepAliveModulePath"/>; loading it again does nothing.</summary>
    public static Task LoadKeepAliveAsync(IJSRuntime jsRuntime) => LoadAsync(jsRuntime, KeepAliveModulePath);

    private static async Task LoadAsync(IJSRuntime jsRuntime, string modulePath)
    {
        try
        {
            // The module only registers its listeners or its timer, which stay when the reference is released.
            if (await jsRuntime.InvokeAsync<IJSObjectReference?>("import", modulePath) is { } module)
            {
                await module.DisposeAsync();
            }
        }
        catch (Exception exception) when (exception is JSDisconnectedException or OperationCanceledException or JSException)
        {
            // Without the sign-out script the browser posts the form itself, which signs out this tab only; without the
            // keep-alive only loading a page renews the session.
        }
    }
}
