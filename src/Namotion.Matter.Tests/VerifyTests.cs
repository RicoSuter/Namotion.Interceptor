using PublicApiGenerator;

namespace Namotion.Matter.Tests;

public class VerifyChecksTests
{
    [Fact]
    public Task Run() => VerifyChecks.Run();

    /// <summary>
    /// Snapshot of the assembly's public API. When this fails after an intentional API change,
    /// review the diff and accept by replacing the .verified.txt file with the test's .received.txt.
    /// The generated types in Namotion.Matter.Clusters are left out: GeneratedCodeTests guards them.
    /// </summary>
    [Fact]
    public Task PublicApi() => Verify(typeof(IMatterController).Assembly.GeneratePublicApi(new ApiGeneratorOptions
    {
        DenyNamespacePrefixes = ["System", "XamlGeneratedNamespace", "Namotion.Matter.Clusters"]
    }));
}
