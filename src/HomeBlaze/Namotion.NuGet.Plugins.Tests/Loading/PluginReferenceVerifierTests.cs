using Namotion.NuGet.Plugins.Loading;
using Xunit;

namespace Namotion.NuGet.Plugins.Tests.Loading;

public class PluginReferenceVerifierTests : IClassFixture<ReferenceVerificationFixture>
{
    private readonly ReferenceVerificationFixture _fixture;

    public PluginReferenceVerifierTests(ReferenceVerificationFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public void WhenTheHostHasEveryReferencedMember_ThenNothingIsReported()
    {
        // Arrange
        const int hostVersion = 1;

        // Act
        var messages = _fixture.RunWithPlugin(hostVersion, PluginReferenceVerifier.Verify);

        // Assert
        Assert.Empty(messages);
    }

    [Fact]
    public void WhenAReferencedMethodIsMissing_ThenItIsReported()
    {
        // Arrange
        const int hostVersion = 2;

        // Act
        var messages = _fixture.RunWithPlugin(hostVersion, PluginReferenceVerifier.Verify);

        // Assert
        Assert.Contains(messages, message => message.Contains("Removed"));
    }

    [Fact]
    public void WhenAReferencedTypeIsMissing_ThenItIsReported()
    {
        // Arrange
        const int hostVersion = 2;

        // Act
        var messages = _fixture.RunWithPlugin(hostVersion, PluginReferenceVerifier.Verify);

        // Assert
        Assert.Contains(messages, message => message.Contains("Gone"));
    }

    [Fact]
    public void WhenAHostInterfaceGainedAMember_ThenTheImplementingTypeIsReported()
    {
        // Arrange
        const int hostVersion = 2;

        // Act
        var messages = _fixture.RunWithPlugin(hostVersion, PluginReferenceVerifier.Verify);

        // Assert
        Assert.Contains(messages, message => message.Contains("Second") || message.Contains("ContractImplementation"));
    }
}
