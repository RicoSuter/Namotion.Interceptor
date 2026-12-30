using System.Numerics;
using System.Xml.Linq;

namespace Namotion.ZWave.Generator.Model;

/// <summary>
/// Reads zwave.xml into one model per command class with the commands of its latest version.
/// </summary>
internal static class ZWaveXmlReader
{
    /// <exception cref="InvalidDataException">The XML has data the generator does not understand, or an override matches nothing.</exception>
    public static IReadOnlyList<CommandClassModel> Read(XDocument document, ZWaveGeneratorOverrides overrides)
    {
        var root = document.Root ?? throw new InvalidDataException("zwave.xml has no root element.");
        var usage = new OverrideUsage(overrides);
        var commandClasses = new List<CommandClassModel>();
        foreach (var versions in root.Elements("cmd_class")
                     .GroupBy(element => XmlValues.Byte(element, "key"))
                     .Select(group => group.OrderBy(element => XmlValues.Byte(element, "version")).ToArray()))
        {
            if (!usage.IsExcluded(XmlValues.Text(versions[^1], "name")))
            {
                commandClasses.Add(ReadCommandClass(versions, usage));
            }
        }

        usage.ThrowIfUnused();
        return commandClasses.OrderBy(commandClass => commandClass.Id).ToList();
    }

    private static CommandClassModel ReadCommandClass(XElement[] versions, OverrideUsage usage)
    {
        var latest = versions[^1];
        var name = XmlValues.Text(latest, "name");
        var latestKeys = latest.Elements("cmd").Select(command => XmlValues.Byte(command, "key")).ToHashSet();
        foreach (var older in versions[..^1])
        {
            var removed = older.Elements("cmd").FirstOrDefault(command => !latestKeys.Contains(XmlValues.Byte(command, "key")));
            if (removed is not null)
            {
                throw new InvalidDataException($"{name} version {XmlValues.Byte(older, "version")} has {XmlValues.Text(removed, "name")}, which the latest version lacks.");
            }
        }

        var commands = latest.Elements("cmd")
            .Select(command => ReadCommand(name, versions, command, usage))
            .OrderBy(command => command.Id)
            .ToList();
        return new CommandClassModel(XmlValues.Byte(latest, "key"), name, XmlValues.OptionalText(latest, "help") ?? name, XmlValues.Byte(latest, "version"), commands)
        {
            HasValueReports = usage.HasValueReports(name)
        };
    }

    private static CommandModel ReadCommand(string commandClassName, XElement[] versions, XElement command, OverrideUsage usage)
    {
        var built = BuildCommand(commandClassName, versions, command, usage);
        var model = built with
        {
            CommandMask = GetCommandMask(command),
            ValueReportKeys = usage.FindValueReportKeys(commandClassName, built.XmlName),
            IsValueReportExcluded = usage.IsValueReportExcluded(commandClassName, built.XmlName)
        };
        if (model.OpaqueReason is { } opaqueReason)
        {
            usage.ThrowIfConditionalParameters(commandClassName, model.XmlName, opaqueReason);
        }

        return model;
    }

    private static byte GetCommandMask(XElement command)
    {
        if (command.Attribute("cmd_mask") is null)
        {
            return byte.MaxValue;
        }

        var mask = XmlValues.Byte(command, "cmd_mask");
        var id = XmlValues.Byte(command, "key");

        // The data bits must be the low bits of the command byte, so they never overlap the command ID.
        if (!BitOperations.IsPow2((byte)~mask + 1))
        {
            throw new InvalidDataException($"{XmlValues.Text(command, "name")} has the command mask 0x{mask:X2}, whose data bits are no run from bit 0.");
        }

        return mask != 0 && (id & ~mask) == 0
            ? mask
            : throw new InvalidDataException($"{XmlValues.Text(command, "name")} has the command mask 0x{mask:X2}, which does not hold its key 0x{id:X2}.");
    }

    private static CommandModel BuildCommand(string commandClassName, XElement[] versions, XElement command, OverrideUsage usage)
    {
        var id = XmlValues.Byte(command, "key");
        var name = XmlValues.Text(command, "name");
        var help = XmlValues.OptionalText(command, "help") ?? name;
        var history = versions
            .Select(version => (Version: XmlValues.Byte(version, "version"), Command: version.Elements("cmd").FirstOrDefault(candidate => XmlValues.Byte(candidate, "key") == id)))
            .Where(entry => entry.Command is not null)
            .Select(entry => (entry.Version, Command: entry.Command!))
            .ToArray();
        var minimumVersion = history[0].Version;
        CommandModel Opaque(string reason) => new(id, name, help, minimumVersion, [], reason);

        if (usage.FindOpaqueReason(commandClassName, name) is { } overrideReason)
        {
            return Opaque(overrideReason);
        }

        if (!LayoutBuilder.TryBuild(command, out var parameters, out var reason))
        {
            return Opaque(reason);
        }

        var shapes = history.Select(entry => (entry.Version, Shape: LayoutBuilder.GetShape(entry.Command))).ToArray();
        var latestShape = shapes[^1].Shape;
        foreach (var (version, shape) in shapes[..^1])
        {
            if (shape.Count > latestShape.Count || !shape.SequenceEqual(latestShape.Take(shape.Count)))
            {
                return Opaque($"The layout of version {version} is not a prefix of the layout of version {history[^1].Version}.");
            }
        }

        parameters = parameters
            .Select((parameter, index) => parameter with { MinimumVersion = shapes.First(entry => entry.Shape.Count > index).Version })
            .ToList();
        if (!VersionHistory.TryApply(parameters, history, out parameters, out var historyReason))
        {
            return Opaque(historyReason);
        }

        parameters = usage.ApplyConditions(commandClassName, name, parameters);
        parameters = usage.ApplyNamedValues(commandClassName, name, parameters);
        return LayoutValidator.TryValidate(parameters, minimumVersion, out var validationReason)
            ? new CommandModel(id, name, help, minimumVersion, parameters, null)
            : Opaque(validationReason);
    }
}
