using System.ComponentModel;
using HomeBlaze.Abstractions.Attributes;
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

        HomeId = null;
        ConnectedHomeId = null;
        IsConnected = false;
        DeviceConfigurations = [];
    }

    /// <summary>Gets or sets the home ID of the network the configuration belongs to; set from the stick at the first connect.</summary>
    [Configuration]
    public partial uint? HomeId { get; set; }

    /// <summary>Gets or sets the configuration per node ID.</summary>
    [Configuration]
    public partial Dictionary<int, ZWaveDeviceConfiguration> DeviceConfigurations { get; set; }

    /// <summary>Gets whether the stick is connected.</summary>
    [State(IsDiscrete = true)]
    public partial bool IsConnected { get; internal set; }

    // The home ID of the stick at the last connect; tracked so that the derived properties that read it change.
    internal partial uint? ConnectedHomeId { get; set; }

    /// <summary>Gets whether the stick belongs to another network than the configured one, so the device configurations are not applied.</summary>
    [Derived]
    [State(Position = 402, IsDiscrete = true)]
    [Category("Network")]
    public bool IsHomeIdMismatch => ConnectedHomeId is { } connected && HomeId is { } configured && connected != configured;

    internal TimeProvider TimeProvider { get; set; } = TimeProvider.System;

    internal ILogger Logger => _logger;

    internal ILoggerFactory LoggerFactory => _loggerFactory;

    internal ZWaveController? Controller { get; private set; }

    internal string? GetConfiguredName(int nodeId) => IsHomeIdMismatch ? null : DeviceConfigurations.GetValueOrDefault(nodeId)?.Name;

    internal ZWaveDeviceConfiguration? GetDeviceConfiguration(int nodeId) => DeviceConfigurations.GetValueOrDefault(nodeId);

    // Applies the entry without writing the configuration anywhere, so it returns false.
    internal Task<bool> UpdateDeviceConfigurationAsync(int nodeId, ZWaveDeviceConfiguration? configuration, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var configurations = new Dictionary<int, ZWaveDeviceConfiguration>(DeviceConfigurations);
        if (configuration is null || configuration.IsEmpty)
        {
            configurations.Remove(nodeId);
        }
        else
        {
            configurations[nodeId] = configuration;
        }

        DeviceConfigurations = configurations;
        return Task.FromResult(false);
    }

    /// <inheritdoc />
    protected override Task ExecuteAsync(CancellationToken stoppingToken) => Task.CompletedTask;
}
