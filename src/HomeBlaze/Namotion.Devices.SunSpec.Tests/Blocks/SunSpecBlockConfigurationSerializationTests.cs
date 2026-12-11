using HomeBlaze.Services;
using HomeBlaze.Services.Lifecycle;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Devices.SunSpec.Blocks;
using Namotion.Devices.SunSpec.Tests.Testing;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Tracking;
using Namotion.Interceptor.Tracking.Lifecycle;

namespace Namotion.Devices.SunSpec.Tests.Blocks;

public class SunSpecBlockConfigurationSerializationTests
{
    [Theory]
    [InlineData(ConfigurationNaming.JsonProperty)]
    [InlineData(ConfigurationNaming.CSharpProperty)]
    public void WhenDeviceWithBlocksIsSerialized_ThenDeserializingRestoresTheBlocks(ConfigurationNaming naming)
    {
        // Arrange
        var typeProvider = new TypeProvider();
        typeProvider.AddTypes([typeof(SunSpecDevice)]);
        var services = new ServiceCollection();
        services.AddSingleton<ILogger<SunSpecDevice>>(NullLogger<SunSpecDevice>.Instance);
        var serializer = new ConfigurableSubjectSerializer(typeProvider, services.BuildServiceProvider());

        var context = InterceptorSubjectContext.Create()
            .WithRegistry()
            .WithLifecycle()
            .WithService<IPropertyLifecycleHandler>(() => new PropertyAttributeInitializer(), handler => handler is PropertyAttributeInitializer);
        var device = new SunSpecDevice(NullLogger<SunSpecDevice>.Instance);
        _ = new TestHost(context) { Device = device };
        device.Blocks =
        [
            new SunSpecBlockConfiguration { Name = "Battery", Definition = "solaredge_battery", Address = 57600, UnitId = 2 },
            new SunSpecBlockConfiguration { Name = "Meter", Definition = "meter", Address = 0xE100 }
        ];

        // Act
        var json = serializer.Serialize(device, naming);
        var restored = (SunSpecDevice?)serializer.Deserialize(json, naming);

        // Assert
        Assert.True(json.Contains("Battery", StringComparison.Ordinal), json);
        Assert.NotNull(restored);
        Assert.Equal(device.Blocks, restored.Blocks);
    }
}
