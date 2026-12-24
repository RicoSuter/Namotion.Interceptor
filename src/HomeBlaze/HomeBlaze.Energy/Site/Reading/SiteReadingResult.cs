using System.Collections.Immutable;
using HomeBlaze.Energy.Surplus;

namespace HomeBlaze.Energy.Site.Reading;

/// <summary>
/// The power flows of a site now, or what is missing for them.
/// </summary>
/// <param name="Reading">The power flows, or null when an input is missing.</param>
/// <param name="Missing">Every missing input, empty with a reading.</param>
internal sealed record SiteReadingResult(SiteReading? Reading, ImmutableArray<MissingInput> Missing);
