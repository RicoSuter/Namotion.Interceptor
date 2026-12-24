using System.Text.Json;
using System.Text.Json.Serialization;

namespace HomeBlaze.Energy.Tests.Testing;

/// <summary>
/// Describes results with all digits, to compare whether they are exactly the same.
/// </summary>
internal static class ResultDescription
{
    // A day profile has NaN where nothing is recorded.
    private static readonly JsonSerializerOptions Options = new() { NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals };

    public static string Describe<T>(T results) => JsonSerializer.Serialize(results, Options);
}
