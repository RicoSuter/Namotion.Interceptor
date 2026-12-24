using Microsoft.AspNetCore.Components;
using Namotion.Interceptor.Blazor;

namespace HomeBlaze.Energy.Blazor.Status;

/// <summary>A component that compares times with the clock, so it renders at the start of every minute also when nothing that it reads changes.</summary>
public abstract class MinuteComponentBase : TrackedComponentBase, IDisposable
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);

    private ITimer? _timer;

    /// <summary>The clock that the component compares times with.</summary>
    [Inject] protected TimeProvider TimeProvider { get; set; } = null!;

    /// <inheritdoc />
    protected override void OnAfterRender(bool firstRender)
    {
        if (firstRender)
        {
            // With the clock, so that a time that is shown without seconds is not announced anymore when its minute is over.
            var untilNextMinute = Interval - new TimeSpan(TimeProvider.GetUtcNow().Ticks % Interval.Ticks);
            _timer = TimeProvider.CreateTimer(_ => InvokeAsync(StateHasChanged), null, untilNextMinute, Interval);
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        Dispose(disposing: true);
        GC.SuppressFinalize(this);
    }

    /// <summary>Ends the rendering every minute.</summary>
    protected virtual void Dispose(bool disposing)
    {
        if (disposing)
        {
            _timer?.Dispose();
        }
    }
}
