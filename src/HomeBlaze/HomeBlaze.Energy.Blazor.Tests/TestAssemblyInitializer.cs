using System.Globalization;
using System.Runtime.CompilerServices;

namespace HomeBlaze.Energy.Blazor.Tests;

internal static class TestAssemblyInitializer
{
    /// <summary>
    /// A render that a change of a subject causes runs on a thread of the pool, which does not have the culture of the test but this default.
    /// </summary>
    [ModuleInitializer]
    internal static void Initialize() => CultureInfo.DefaultThreadCurrentCulture = CultureInfo.GetCultureInfo("en-US");
}
