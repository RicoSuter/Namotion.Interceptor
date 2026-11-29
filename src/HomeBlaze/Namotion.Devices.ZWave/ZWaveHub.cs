using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Namotion.Interceptor.Attributes;
using Namotion.ZWave;

namespace Namotion.Devices.ZWave;

/// <summary>A Z-Wave network on a USB stick or a network bridge, with a <see cref="ZWaveDevice"/> per node.</summary>
[InterceptorSubject]
public partial class ZWaveHub : BackgroundService
{
    private readonly ILogger<ZWaveHub> _logger;
    private readonly ILoggerFactory _loggerFactory;

    public ZWaveHub(ILogger<ZWaveHub> logger, ILoggerFactory loggerFactory)
    {
        _logger = logger;
        _loggerFactory = loggerFactory;
    }

    internal TimeProvider TimeProvider { get; set; } = TimeProvider.System;

    internal ILogger Logger => _logger;

    internal ILoggerFactory LoggerFactory => _loggerFactory;

    internal ZWaveController? Controller { get; private set; }

    /// <inheritdoc />
    protected override Task ExecuteAsync(CancellationToken stoppingToken) => Task.CompletedTask;
}
