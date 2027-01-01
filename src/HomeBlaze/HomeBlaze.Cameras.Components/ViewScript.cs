using Microsoft.JSInterop;

namespace HomeBlaze.Cameras.Components;

/// <summary>
/// The script of a view, from its start until the view is gone. Every failure of a call is the one of <see cref="IJSRuntime"/>.
/// </summary>
internal sealed class ViewScript : IAsyncDisposable
{
    private IDisposable? _reference;
    private IJSObjectReference? _module;
    private IJSObjectReference? _script;
    private bool _isDisposed;

    /// <summary>Whether the script has started and is not released.</summary>
    public bool IsRunning => _script is not null;

    /// <summary>
    /// Calls the function of the module, which gets the reference to the view before the other arguments and returns an object
    /// with a function <c>dispose</c>. Releases everything again when the view is gone meanwhile.
    /// </summary>
    public async Task StartAsync<TView>(IJSRuntime javaScript, string modulePath, string function, TView view, params object?[] arguments)
        where TView : class
    {
        _module = await javaScript.InvokeAsync<IJSObjectReference>("import", modulePath);
        if (!_isDisposed)
        {
            var reference = DotNetObjectReference.Create(view);
            _reference = reference;
            _script = await _module.InvokeAsync<IJSObjectReference>(function, [reference, .. arguments]);
        }

        if (_isDisposed)
        {
            await ReleaseAsync();
        }
    }

    /// <summary>Calls a function of the running script.</summary>
    public ValueTask CallAsync(string function, params object?[] arguments) => _script!.InvokeVoidAsync(function, arguments);

    /// <summary>Whether a call failed because the script threw or the circuit is gone.</summary>
    public static bool IsFailure(Exception exception) =>
        exception is JSDisconnectedException or JSException or OperationCanceledException;

    public async ValueTask DisposeAsync()
    {
        _isDisposed = true;
        try
        {
            await ReleaseAsync();
        }
        catch (Exception exception) when (IsFailure(exception))
        {
            // The circuit is gone, and the browser released the script with the page.
        }
    }

    private async Task ReleaseAsync()
    {
        var (script, module) = (_script, _module);
        _script = null;
        _module = null;
        _reference?.Dispose();
        if (script is not null)
        {
            await script.InvokeVoidAsync("dispose");
            await script.DisposeAsync();
        }

        if (module is not null)
        {
            await module.DisposeAsync();
        }
    }
}
