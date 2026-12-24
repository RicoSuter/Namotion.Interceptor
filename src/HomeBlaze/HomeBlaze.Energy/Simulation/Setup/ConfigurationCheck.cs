using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json;
using HomeBlaze.Energy.Configuration;
using HomeBlaze.Energy.Configuration.Notifications;

namespace HomeBlaze.Energy.Simulation.Setup;

/// <summary>
/// Turns invalid values into an <see cref="EnergyConfigurationException"/> that names the entry of the configuration.
/// </summary>
internal static class ConfigurationCheck
{
    /// <summary>
    /// What is said about a number that cannot be calculated with.
    /// </summary>
    public const string TooLarge = "A number is too large.";

    /// <summary>
    /// Gets a value that must be set.
    /// </summary>
    public static decimal GetRequired(string entry, string setting, decimal? value) =>
        value ?? throw new EnergyConfigurationException($"{entry}: {setting} is missing.");

    /// <summary>
    /// Rejects an explicit null in a list of a configuration file.
    /// </summary>
    public static void ThrowIfNull(string entry, [NotNull] object? value)
    {
        if (value is null)
        {
            throw new EnergyConfigurationException($"{entry} is empty.");
        }
    }

    /// <summary>
    /// Rejects a name under which an entry would not be found.
    /// </summary>
    public static void ThrowIfInvalidName(string entry, string name)
    {
        if (!EntryName.IsValid(name))
        {
            throw new EnergyConfigurationException($"{entry}: The name is a part of addresses. It must not be empty or contain / [ ] or %.");
        }
    }

    /// <summary>
    /// Rejects keys of a configuration file that name no setting. Without it, a misspelled setting would silently keep its default.
    /// </summary>
    public static void ThrowIfUnknown(string entry, Dictionary<string, JsonElement>? unknownSettings)
    {
        var names = IgnoredSettings.GetUnknownNames(unknownSettings).ToArray();
        if (names.Length > 0)
        {
            throw new EnergyConfigurationException(
                $"{entry}: unknown setting '{string.Join("', '", names)}'. Correct or remove it in the configuration file.");
        }
    }

    /// <summary>
    /// Rejects a number in a configuration file that is no option.
    /// </summary>
    public static void ThrowIfUndefined<T>(string entry, string setting, T value)
        where T : struct, Enum
    {
        if (!Enum.IsDefined(value))
        {
            var names = Enum.GetNames<T>();
            throw new EnergyConfigurationException($"{entry}: {setting} is {value}. It must be {string.Join(", ", names[..^1])} or {names[^1]}.");
        }
    }

    /// <summary>
    /// Rejects a number in a configuration file that contains no topic.
    /// </summary>
    public static void ThrowIfUndefined(NotificationTopics topics)
    {
        if ((topics & ~(NotificationTopics.Problems | NotificationTopics.Throttling | NotificationTopics.Sessions)) != NotificationTopics.None)
        {
            throw new EnergyConfigurationException(
                $"Energy manager: NotifyAbout is {topics}. It must be None, or one or several of Problems, Throttling and Sessions.");
        }
    }

    /// <summary>
    /// Gets the name of another entry, or null without one. An editor can leave an empty text.
    /// </summary>
    public static string? GetName(string? name) => string.IsNullOrWhiteSpace(name) ? null : name;

    /// <summary>
    /// Creates a part of the simulation. These check their values themselves, but do not know which entry they come from.
    /// </summary>
    public static T Create<T>(string entry, Func<T> create)
    {
        try
        {
            return create();
        }
        catch (ArgumentException exception)
        {
            var text = exception.Message.Split(" (Parameter '", 2)[0];
            var setting = exception is ArgumentOutOfRangeException { ActualValue: { } value }
                ? string.Create(CultureInfo.InvariantCulture, $"{exception.ParamName} is {value}. ")
                : string.Empty;
            throw new EnergyConfigurationException($"{entry}: {setting}{text}");
        }
        catch (OverflowException)
        {
            throw new EnergyConfigurationException($"{entry}: {TooLarge}");
        }
    }
}
