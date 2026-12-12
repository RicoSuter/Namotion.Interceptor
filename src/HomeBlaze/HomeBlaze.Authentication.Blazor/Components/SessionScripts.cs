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

    /// <summary>The script of <see cref="UserMenu"/>, which requests <see cref="AccountEndpoints.KeepAlivePath"/> while the page is open.</summary>
    internal const string KeepAliveModulePath = "./_content/HomeBlaze.Authentication.Blazor/Components/UserMenu.razor.js";

    /// <summary>
    /// Loads the script at <paramref name="modulePath"/> and, with <paramref name="startArgument"/>, calls its
    /// <c>start</c> function with it; loading or starting it again does nothing.
    /// </summary>
    public static async Task LoadAsync(IJSRuntime jsRuntime, string modulePath, string? startArgument = null)
    {
        try
        {
            // The module only registers its listeners or its timer, which stay when the reference is released.
            if (await jsRuntime.InvokeAsync<IJSObjectReference?>("import", modulePath) is { } module)
            {
                if (startArgument is not null)
                {
                    await module.InvokeVoidAsync("start", startArgument);
                }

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
