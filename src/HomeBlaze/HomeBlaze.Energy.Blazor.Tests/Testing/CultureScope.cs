using System.Globalization;

namespace HomeBlaze.Energy.Blazor.Tests.Testing;

/// <summary>Formats numbers and money of a test like a culture, until it is disposed.</summary>
internal sealed class CultureScope : IDisposable
{
    private readonly CultureInfo _previous = CultureInfo.CurrentCulture;

    public CultureScope(string name = "en-US") => CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(name);

    public void Dispose() => CultureInfo.CurrentCulture = _previous;
}
