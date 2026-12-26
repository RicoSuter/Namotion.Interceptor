using Microsoft.JSInterop;

namespace HomeBlaze.Authentication.Blazor.Components;

/// <summary>
/// Loads the script of <see cref="SignOutForm"/>, which signs out with its forms and then reloads the other tabs of the
/// browser, and reloads this tab when another one signs out, so that no circuit keeps the session of the browser.
/// </summary>
internal static class SignOutScript
{
    internal const string ModulePath = "./_content/HomeBlaze.Authentication.Blazor/Components/SignOutForm.razor.js";

    public static async Task LoadAsync(IJSRuntime jsRuntime)
    {
        try
        {
            // The module only registers its listeners, which stay when the reference is released.
            if (await jsRuntime.InvokeAsync<IJSObjectReference?>("import", ModulePath) is { } module)
            {
                await module.DisposeAsync();
            }
        }
        catch (Exception exception) when (exception is JSDisconnectedException or OperationCanceledException or JSException)
        {
            // Without the script the browser posts the form itself, which signs out this tab only.
        }
    }
}
