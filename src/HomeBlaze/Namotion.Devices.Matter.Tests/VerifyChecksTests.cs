using PublicApiGenerator;

namespace Namotion.Devices.Matter.Tests;

public class VerifyChecksTests
{
    [Fact]
    public Task Run() => VerifyChecks.Run();

    /// <summary>
    /// Snapshot of the assembly's public API. When this fails after an intentional API change,
    /// review the diff and accept by replacing the .verified.txt file with the test's .received.txt.
    /// The generated subjects in Namotion.Devices.Matter.Clusters are left out: GeneratedSubjectTests guards them.
    /// </summary>
    [Fact]
    public Task PublicApi() => Verify(typeof(MatterController).Assembly.GeneratePublicApi(new ApiGeneratorOptions
    {
        DenyNamespacePrefixes = ["System", "XamlGeneratedNamespace", "Namotion.Devices.Matter.Clusters"]
    }));
}
