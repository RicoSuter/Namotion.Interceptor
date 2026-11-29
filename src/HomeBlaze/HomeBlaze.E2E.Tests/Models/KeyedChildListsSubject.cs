using Namotion.Interceptor.Attributes;

namespace HomeBlaze.E2E.Tests.Models;

/// <summary>
/// Lists of children in a dictionary with text keys, which the pane of this subject shows as the titles of its rows,
/// each with the number of children of its list.
/// </summary>
[InterceptorSubject]
public partial class KeyedChildListsSubject
{
    public KeyedChildListsSubject()
    {
        Items = new Dictionary<string, ChildListSubject>();
    }

    public partial Dictionary<string, ChildListSubject> Items { get; set; }
}
