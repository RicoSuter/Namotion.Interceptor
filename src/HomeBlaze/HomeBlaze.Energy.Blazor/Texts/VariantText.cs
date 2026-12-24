namespace HomeBlaze.Energy.Blazor.Texts;

/// <summary>The names of what is compared.</summary>
internal static class VariantText
{
    /// <summary>The recorded values.</summary>
    public const string Real = "What really happened";

    /// <summary>The time without the energy manager, which is simulated while it really controlled the cars.</summary>
    public const string WithoutManager = "Without the energy manager";

    /// <summary>The time with the energy manager, which is simulated while it did not.</summary>
    public const string WithManager = "With the energy manager";

    /// <summary>Gets the name of a side for a phone, on which the sides are narrow or below each other.</summary>
    public static string GetShort(string name) => name == WithManager ? "With it: " : "Without it: ";
}
