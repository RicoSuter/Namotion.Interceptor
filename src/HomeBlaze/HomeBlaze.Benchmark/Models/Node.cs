using System.Collections.Generic;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Benchmark.Models;

[InterceptorSubject]
public partial class Node
{
    public Node()
    {
        Children = [];
    }

    public partial string? Name { get; set; }

    public partial Node? Child { get; set; }

    public partial Dictionary<string, Node> Children { get; set; }
}
