using Microsoft.Extensions.Hosting;
using Namotion.Interceptor.Attributes;

namespace Namotion.Interceptor.Hosting.Tests.Models;

/// <summary>
/// A subject that runs as a background service and, once <see cref="CallGate"/> completes, attaches or detaches a
/// service with its stopping token. Records <c>caller:Ready</c>, <c>caller:Called</c> and then <c>caller:Completed</c>,
/// <c>caller:Canceled</c> when the call ends canceled with the stopping token canceled, or <c>caller:Failed</c>.
/// </summary>
[InterceptorSubject]
public partial class CallingBackgroundService : BackgroundService
{
    private const string Name = "caller";

    private readonly RecordingLifecycleService _service;
    private readonly bool _detach;
    private readonly LifecycleRecorder _recorder;

    /// <param name="service">The service to attach, or to attach at start and detach once the gate completes.</param>
    /// <param name="detach">Whether the gated call is a detach.</param>
    /// <param name="recorder">The recorder of the outcome.</param>
    public CallingBackgroundService(RecordingLifecycleService service, bool detach, LifecycleRecorder recorder)
    {
        _service = service;
        _detach = detach;
        _recorder = recorder;
    }

    public TaskCompletionSource CallGate { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        IHostedServiceAttachment? attachment = null;
        if (_detach)
        {
            attachment = await this.AttachHostedServiceAsync(() => _service, stoppingToken);
        }

        _recorder.Record(Name, "Ready");
        await CallGate.Task.WaitAsync(stoppingToken);

        Task call = attachment is not null
            ? this.DetachHostedServiceAsync(attachment, stoppingToken)
            : this.AttachHostedServiceAsync(() => _service, stoppingToken);
        _recorder.Record(Name, "Called");
        try
        {
            await call;
            _recorder.Record(Name, "Completed");
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            _recorder.Record(Name, "Canceled");
        }
        catch (Exception)
        {
            _recorder.Record(Name, "Failed");
        }
    }
}
