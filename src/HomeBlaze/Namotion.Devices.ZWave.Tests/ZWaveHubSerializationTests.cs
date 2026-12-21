using System.Text.Json;
using HomeBlaze.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Interceptor;

namespace Namotion.Devices.ZWave.Tests;

/// <summary>Writes and reads the hub's configuration with the serializer that stores it in HomeBlaze.</summary>
public sealed class ZWaveHubSerializationTests : IDisposable
{
    private readonly ServiceProvider _services;
    private readonly IInterceptorSubjectContext _context;

    public ZWaveHubSerializationTests()
    {
        var services = new ServiceCollection();
        services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        services.AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance);
        _context = SubjectContextFactory.Create(services);
        services.AddSingleton(_context);
        _services = services.BuildServiceProvider();
    }

    public void Dispose() => _services.Dispose();

    [Fact]
    public void WhenTheHubIsSerialized_ThenDeviceNamesAndHiddenFlagsSurviveTheRoundTrip()
    {
        // Arrange
        var serializer = new ConfigurableSubjectSerializer(new TypeProvider().AddAssembly(typeof(ZWaveHub).Assembly), _services);
        var hub = new ZWaveHub(NullLogger<ZWaveHub>.Instance, NullLoggerFactory.Instance)
        {
            PortName = "/dev/ttyZWaveTest",
            HomeId = 0x12345678,
            DeviceConfigurations = new Dictionary<int, ZWaveDeviceConfiguration>
            {
                [20] = new() { Name = "Living room plug" },
                [21] = new() { IsHidden = true },
                [22] = new() { Name = "Garage", IsHidden = true }
            }
        };
        ((IInterceptorSubject)hub).Context.AddFallbackContext(_context);

        // Act
        var json = serializer.Serialize(hub);
        var copy = Assert.IsType<ZWaveHub>(serializer.Deserialize(json));

        // Assert
        using var document = JsonDocument.Parse(json);
        var configurations = document.RootElement.GetProperty("deviceConfigurations");
        Assert.Equal("Living room plug", configurations.GetProperty("20").GetProperty("name").GetString());
        Assert.True(configurations.GetProperty("21").GetProperty("isHidden").GetBoolean());
        Assert.Equal(hub.DeviceConfigurations, copy.DeviceConfigurations);
        Assert.Equal((uint)0x12345678, copy.HomeId);
    }
}
