using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using Microsoft.Extensions.Hosting;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Services.Tests.DataDirectories;

/// <summary>
/// A hosted owner that asks for its data folder when it starts to run, and once more in its stop when it got it, as a
/// subject that writes its final state there does. A failure other than its own stop is recorded, as a subject reports
/// it in its status.
/// </summary>
[InterceptorSubject]
public partial class DataFolderConsumer : BackgroundService, IConfigurable, IDataDirectoryOwner
{
    private readonly TaskCompletionSource _requested = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource<string> _directory = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource<string> _directoryInStop = new(TaskCreationOptions.RunContinuationsAsynchronously);

    [Configuration]
    public partial string? DataDirectoryId { get; set; }

    /// <summary>Completes once the run asked for the folder.</summary>
    public Task Requested => _requested.Task;

    /// <summary>Completes with the folder that the run got.</summary>
    public Task<string> Directory => _directory.Task;

    /// <summary>Completes with the folder that the stop got, or fails with what the request in the stop threw.</summary>
    public Task<string> DirectoryInStop => _directoryInStop.Task;

    /// <summary>The failure of the run other than its stop, or null.</summary>
    public Exception? Error { get; private set; }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken);
        if (_directory.Task.IsCompletedSuccessfully)
        {
            try
            {
                _directoryInStop.TrySetResult(await this.GetDataDirectoryAsync(cancellationToken) ?? string.Empty);
            }
            catch (Exception exception)
            {
                _directoryInStop.TrySetException(exception);
            }
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            _requested.TrySetResult();
            _directory.TrySetResult(await this.GetDataDirectoryAsync(stoppingToken) ?? string.Empty);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Stopped.
        }
        catch (Exception exception)
        {
            Error = exception;
        }
    }

    public Task ApplyConfigurationAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
