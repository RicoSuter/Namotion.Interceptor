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
        var hostPath = _fixture.HostVersion1Path;

        // Act
        var messages = _fixture.RunWithPlugin(hostPath, PluginReferenceVerifier.Verify);

        // Assert
        Assert.Empty(messages);
    }

    [Fact]
    public void WhenAReferencedMethodIsMissing_ThenItIsReported()
    {
        // Arrange & Act
        var messages = _fixture.HostVersion2Messages;

        // Assert
        Assert.Contains(messages, message => message.Contains("Removed"));
    }

    [Fact]
    public void WhenAReferencedTypeIsMissing_ThenItIsReported()
    {
        // Arrange & Act
        var messages = _fixture.HostVersion2Messages;

        // Assert
        Assert.Contains(messages, message => message.Contains("Gone"));
    }

    [Fact]
    public void WhenAHostInterfaceGainedAMember_ThenTheImplementingTypeIsReported()
    {
        // Arrange & Act
        var messages = _fixture.HostVersion2Messages;

        // Assert
        Assert.Contains(messages, message => message.Contains("Second") && message.Contains("ContractImplementation"));
    }

    [Fact]
    public void WhenAReferenceNeedsAGenericContext_ThenItIsSkipped()
    {
        // Arrange & Act
        var messages = _fixture.HostVersion2Messages;

        // Assert
        Assert.DoesNotContain(messages, message => message.Contains("Box") || message.Contains("List"));
    }

    [Fact]
    public void WhenCreatingAFailureReason_ThenItListsTheMessages()
    {
        // Arrange
        string[] messages = ["First", "Second"];

        // Act
        var reason = PluginReferenceVerifier.CreateFailureReason(messages);

        // Assert
        Assert.Equal("References of the plugin do not resolve: First; Second", reason);
    }

    [Fact]
    public void WhenCreatingAFailureReasonForMoreThanTwentyMessages_ThenTheRestIsCounted()
    {
        // Arrange
        var messages = Enumerable.Range(1, 23).Select(index => "M" + index).ToArray();

        // Act
        var reason = PluginReferenceVerifier.CreateFailureReason(messages);

        // Assert
        Assert.Equal(
            "References of the plugin do not resolve: " + string.Join("; ", messages.Take(20)) + " and 3 more",
            reason);
    }
}
