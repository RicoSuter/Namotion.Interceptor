using HomeBlaze.Services;
using HomeBlaze.Virtual.Dictionaries;
using HomeBlaze.Virtual.Json;
using HomeBlaze.Virtual.Validation;
using Microsoft.Extensions.Logging;

namespace HomeBlaze.Virtual.Runtime;

/// <summary>What the subjects of one virtual subject share to materialize and compute their properties.</summary>
internal sealed record VirtualRuntime(SubjectPathResolver Resolver, TimeProvider TimeProvider, ILogger Logger)
{
    /// <summary>
    /// The entries the materializer skipped because another property of their subject, nested subjects included, has
    /// their name. The virtual subject clears it before it applies its entries and reports it after; used under the
    /// lifecycle lock.
    /// </summary>
    public List<VirtualPropertyIssue> TakenNames { get; } = [];

    /// <summary>The integrals, nested subjects included; the virtual subject starts and stops them.</summary>
    public VirtualIntegrals Integrals { get; } = new(Resolver, TimeProvider, Logger);

    /// <summary>
    /// The JSON entries in the order of the entries, nested subjects included. The materializer adds an entry once, when it
    /// creates the property; used under the lifecycle lock.
    /// </summary>
    public List<JsonEntry> JsonEntries { get; } = [];

    /// <summary>
    /// The dictionaries in the order of the entries, nested subjects included. The materializer adds a dictionary once,
    /// when it creates the property; used under the lifecycle lock. The JSON entries of their children are not in
    /// <see cref="JsonEntries"/>.
    /// </summary>
    public List<JsonDictionary> JsonDictionaries { get; } = [];
}
