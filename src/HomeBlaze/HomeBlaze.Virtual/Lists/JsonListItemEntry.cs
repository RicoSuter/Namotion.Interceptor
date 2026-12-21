using HomeBlaze.Virtual.Json;
using HomeBlaze.Virtual.Model;

namespace HomeBlaze.Virtual.Lists;

/// <summary>A JSON entry of the children of a list that the validator did not reject, with its parsed query.</summary>
/// <param name="Name">The name of the property on each child.</param>
/// <param name="Query">The query on the item.</param>
/// <param name="DataType">The type of the value.</param>
internal sealed record JsonListItemEntry(string Name, JsonQuery Query, VirtualDataType DataType);
