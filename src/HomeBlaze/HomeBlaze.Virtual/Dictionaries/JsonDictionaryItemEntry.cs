using HomeBlaze.Virtual.Json;
using HomeBlaze.Virtual.Model;

namespace HomeBlaze.Virtual.Dictionaries;

/// <summary>A JSON entry of the children of a dictionary that the validator did not reject, with its parsed query.</summary>
/// <param name="Name">The name of the property on each child.</param>
/// <param name="Query">The query on the item, with its aggregate.</param>
/// <param name="DataType">The type of the value.</param>
internal sealed record JsonDictionaryItemEntry(string Name, JsonQuery Query, VirtualDataType DataType);
