using Opc.Ua;

namespace Namotion.Interceptor.OpcUa.Tests.Client.Loading;

/// <summary>
/// An object node with the children of a <see cref="Models.CyclicSubject"/>, which can refer to any other node.
/// </summary>
internal sealed class CyclicNode(string id)
{
    public string Id { get; } = id;

    public NodeId NameNodeId { get; } = new($"{id}.Name", 2);

    public CyclicNode? First { get; set; }

    public CyclicNode? Second { get; set; }

    public CyclicNode[] Items { get; set; } = [];

    /// <summary>
    /// Creates the browse tree of the nodes.
    /// </summary>
    public static Dictionary<NodeId, ReferenceDescription[]> CreateBrowseTree(IEnumerable<CyclicNode> nodes)
    {
        var browseTree = new Dictionary<NodeId, ReferenceDescription[]>();
        foreach (var node in nodes)
        {
            var itemsNodeId = new NodeId($"{node.Id}.Items", 2);
            List<ReferenceDescription> references =
            [
                CreateReference("Name", node.NameNodeId, NodeClass.Variable),
                CreateReference("Items", itemsNodeId, NodeClass.Object)
            ];
            if (node.First is not null)
            {
                references.Add(node.First.CreateReference("First"));
            }
            if (node.Second is not null)
            {
                references.Add(node.Second.CreateReference("Second"));
            }

            browseTree[new NodeId(node.Id, 2)] = [.. references];
            browseTree[itemsNodeId] = [.. node.Items.Select((item, i) => item.CreateReference($"Items[{i}]"))];
        }

        return browseTree;
    }

    public ReferenceDescription CreateReference(string browseName) => CreateReference(browseName, new NodeId(Id, 2), NodeClass.Object);

    public override string ToString() =>
        $"{Id}: First={First?.Id} Second={Second?.Id} Items=[{string.Join(",", Items.Select(item => item.Id))}]";

    private static ReferenceDescription CreateReference(string browseName, NodeId nodeId, NodeClass nodeClass) => new()
    {
        BrowseName = new QualifiedName(browseName, 2),
        NodeId = nodeId,
        NodeClass = nodeClass
    };
}
