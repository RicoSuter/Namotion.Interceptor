using HomeBlaze.Abstractions.Attributes;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Namotion.Interceptor.OpcUa.Attributes;
using Namotion.Interceptor.OpcUa.Client;
using Namotion.Interceptor.OpcUa.Client.Loading;
using Opc.Ua;
using Opc.Ua.Client;

namespace HomeBlaze.OpcUa.Tests;

public class HomeBlazeOpcUaTypeResolverTests
{
    private readonly HomeBlazeOpcUaTypeResolver _resolver = new(NullLogger.Instance);

    [Fact]
    public void WhenADynamicPropertyIsAdded_ThenItIsStateAndKeepsItsNode()
    {
        // Arrange
        var (session, node, nodeId) = CreateNode();

        // Act
        var attributes = _resolver.GetAttributesForDynamicProperty(
            new OpcUaDynamicPropertyContext(session, node, nodeId, typeof(int), null!, "Speed"));

        // Assert
        AssertStateWithNode(attributes);
    }

    [Fact]
    public void WhenADynamicAttributeIsAdded_ThenItIsStateAndKeepsItsNode()
    {
        // Arrange
        var (session, node, nodeId) = CreateNode();

        // Act
        var attributes = _resolver.GetAttributesForDynamicAttribute(
            new OpcUaDynamicAttributeContext(session, node, nodeId, typeof(int), null!, "Speed"));

        // Assert
        AssertStateWithNode(attributes);
    }

    private static void AssertStateWithNode(Attribute[] attributes)
    {
        Assert.Single(attributes.OfType<StateAttribute>());
        Assert.Equal("Speed", Assert.Single(attributes.OfType<OpcUaNodeAttribute>()).NodeIdentifier);
    }

    private static (ISession Session, ReferenceDescription Node, NodeId NodeId) CreateNode()
    {
        var session = new Mock<ISession>();
        session.SetupGet(instance => instance.NamespaceUris).Returns(new NamespaceTable());
        var nodeId = new NodeId("Speed", 0);
        return (session.Object, new ReferenceDescription { BrowseName = "Speed", NodeId = nodeId }, nodeId);
    }
}
