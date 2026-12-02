using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;

namespace Namotion.ZWave.DeviceDatabase;

/// <summary>
/// The device index prepared for lookups: entries by product, conditions parsed and texts preselected.
/// </summary>
internal sealed class ZWaveDeviceLookup
{
    private readonly FrozenDictionary<(ushort ManufacturerId, ushort ProductType, ushort ProductId), ImmutableArray<ZWaveDeviceLookupEntry>> _entriesByProduct;
    private readonly FrozenDictionary<ushort, string> _manufacturerNames;

    private ZWaveDeviceLookup(ImmutableArray<ZWaveDeviceLookupEntry> entries, FrozenDictionary<ushort, string> manufacturerNames)
    {
        Entries = entries;
        _manufacturerNames = manufacturerNames;
        _entriesByProduct = entries
            .SelectMany(entry => entry.Products.Select(product => (Key: (entry.ManufacturerId, product.ProductType, product.ProductId), Entry: entry)))
            .GroupBy(pair => pair.Key, pair => pair.Entry)
            .ToFrozenDictionary(group => group.Key, group => group.ToImmutableArray());
    }

    /// <summary>The entries in index order.</summary>
    public ImmutableArray<ZWaveDeviceLookupEntry> Entries { get; }

    /// <exception cref="InvalidOperationException">
    /// The index has another format version or invalid content: a null element, a missing name, label or text, an empty
    /// text, a label whose last variant is conditional, a manual that is no http or https link, an unknown comment level,
    /// a duplicate manufacturer ID, or an invalid firmware version or condition.
    /// </exception>
    public static ZWaveDeviceLookup Create(ZWaveDeviceIndex index)
    {
        if (index.FormatVersion != ZWaveDeviceIndex.CurrentFormatVersion)
        {
            throw new InvalidOperationException($"The device index has format version {index.FormatVersion}, but {ZWaveDeviceIndex.CurrentFormatVersion} is required.");
        }

        var manufacturerNames = new Dictionary<ushort, string>();
        foreach (var manufacturer in OrEmpty(index.Manufacturers))
        {
            if (manufacturer?.Name is not { } name)
            {
                throw new InvalidOperationException("The device index has a manufacturer without a name.");
            }

            if (!manufacturerNames.TryAdd(manufacturer.Id, name))
            {
                throw new InvalidOperationException($"The device index has the manufacturer ID 0x{manufacturer.Id:x4} twice.");
            }
        }

        var entries = OrEmpty(index.Devices)
            .Select(entry => new ZWaveDeviceLookupEntry(entry ?? throw new InvalidOperationException("The device index has a device that is null.")))
            .ToImmutableArray();
        return new ZWaveDeviceLookup(entries, manufacturerNames.ToFrozenDictionary());
    }

    public string? GetManufacturerName(ushort manufacturerId) => _manufacturerNames.GetValueOrDefault(manufacturerId);

    public bool TryFind(in ZWaveDeviceConditionContext context, [NotNullWhen(true)] out ZWaveDeviceDescription? description)
    {
        description = null;
        if (!_entriesByProduct.TryGetValue((context.ManufacturerId, context.ProductType, context.ProductId), out var entries))
        {
            return false;
        }

        ZWaveDeviceLookupEntry? selected = null;
        foreach (var entry in entries)
        {
            if (context.FirmwareVersion is { } firmware && (firmware < entry.FirmwareMin || firmware > entry.FirmwareMax))
            {
                continue;
            }

            if (entry.Preferred)
            {
                selected = entry;
                break;
            }

            selected ??= entry;
        }

        description = selected?.Describe(context);
        return description is not null;
    }

    /// <summary>A list that is missing in the index JSON reads as null.</summary>
    internal static IReadOnlyList<T> OrEmpty<T>(IReadOnlyList<T>? list) => list ?? [];
}

/// <summary>
/// A text that applies when <see cref="Condition"/> is null or holds.
/// </summary>
internal readonly record struct ZWaveDeviceLookupVariant<T>(ZWaveDeviceCondition? Condition, T Value);

/// <summary>
/// An index entry with its firmware range and conditions parsed.
/// </summary>
internal sealed class ZWaveDeviceLookupEntry
{
    private readonly ZWaveDeviceLookupVariant<string>[] _label;
    private readonly ZWaveDeviceLookupVariant<string>[] _description;
    private readonly ZWaveDeviceLookupVariant<string>[] _inclusion;
    private readonly ZWaveDeviceLookupVariant<string>[] _exclusion;
    private readonly ZWaveDeviceLookupVariant<string>[] _reset;
    private readonly ZWaveDeviceLookupVariant<string>[] _wakeUp;
    private readonly ZWaveDeviceLookupVariant<Uri>[] _manual;
    private readonly ZWaveDeviceLookupVariant<ZWaveDeviceComment>[] _comments;

    // The comments of an entry without conditional comments, built once instead of on every lookup.
    private readonly ImmutableArray<ZWaveDeviceComment> _fixedComments;

    /// <exception cref="InvalidOperationException">
    /// The entry has no manufacturer, no label or one whose last variant is conditional, a null element or text, an empty
    /// text, a manual that is no http or https link, an unknown comment level, or an invalid firmware version or condition.
    /// </exception>
    public ZWaveDeviceLookupEntry(ZWaveDeviceIndexEntry entry)
    {
        File = entry.File;
        ManufacturerId = entry.ManufacturerId;
        Manufacturer = entry.Manufacturer ?? throw Invalid("no manufacturer");
        Products = ZWaveDeviceLookup.OrEmpty(entry.Products)
            .Select(product => product is null ? throw Invalid("a product that is null") : (product.ProductType, product.ProductId))
            .ToImmutableArray();
        FirmwareMin = ParseVersion(entry.FirmwareMin);
        FirmwareMax = ParseVersion(entry.FirmwareMax);
        Preferred = entry.Preferred;
        _label = Variants(entry.Label, "label", NonEmpty);
        _description = Variants(entry.Description, "description", NonEmpty);
        _inclusion = Variants(entry.Inclusion, "inclusion", NonEmpty);
        _exclusion = Variants(entry.Exclusion, "exclusion", NonEmpty);
        _reset = Variants(entry.Reset, "reset", NonEmpty);
        _wakeUp = Variants(entry.WakeUp, "wake-up", NonEmpty);
        _manual = Variants(entry.Manual, "manual", ParseManualUrl);
        _comments = ZWaveDeviceLookup.OrEmpty(entry.Comments)
            .Select(comment => comment?.Text is { } text
                ? new ZWaveDeviceLookupVariant<ZWaveDeviceComment>(ParseCondition(comment.If), new ZWaveDeviceComment(ParseLevel(comment.Level), NonEmpty(text, "comment")))
                : throw Invalid("a comment without text"))
            .ToArray();
        _fixedComments = _comments.Any(comment => comment.Condition is not null)
            ? default
            : _comments.Select(comment => comment.Value).ToImmutableArray();
        if (_label.Length == 0)
        {
            throw Invalid("no label");
        }

        if (_label[^1].Condition is not null)
        {
            throw Invalid("a label whose last variant is conditional");
        }
    }

    public string File { get; }

    public ushort ManufacturerId { get; }

    public string Manufacturer { get; }

    public ImmutableArray<(ushort ProductType, ushort ProductId)> Products { get; }

    public ZWaveVersion FirmwareMin { get; }

    public ZWaveVersion FirmwareMax { get; }

    public bool Preferred { get; }

    public ZWaveDeviceDescription Describe(in ZWaveDeviceConditionContext context)
        => new(
            context.ManufacturerId,
            context.ProductType,
            context.ProductId,
            Manufacturer,
            // The last label variant is unconditional, so a label is always selected.
            Select(_label, context)!,
            Select(_description, context),
            FirmwareMin,
            FirmwareMax,
            Select(_inclusion, context),
            Select(_exclusion, context),
            Select(_reset, context),
            Select(_wakeUp, context),
            Select(_manual, context),
            _fixedComments.IsDefault ? SelectComments(context) : _fixedComments);

    private static T? Select<T>(ZWaveDeviceLookupVariant<T>[] variants, in ZWaveDeviceConditionContext context)
    {
        foreach (var variant in variants)
        {
            if (variant.Condition is null || variant.Condition.Evaluate(context))
            {
                return variant.Value;
            }
        }

        return default;
    }

    private ImmutableArray<ZWaveDeviceComment> SelectComments(in ZWaveDeviceConditionContext context)
    {
        var builder = ImmutableArray.CreateBuilder<ZWaveDeviceComment>(_comments.Length);
        foreach (var comment in _comments)
        {
            if (comment.Condition is null || comment.Condition.Evaluate(context))
            {
                builder.Add(comment.Value);
            }
        }

        return builder.DrainToImmutable();
    }

    private ZWaveDeviceLookupVariant<T>[] Variants<T>(IReadOnlyList<ZWaveDeviceIndexVariant>? variants, string field, Func<string, string, T> convert)
        => ZWaveDeviceLookup.OrEmpty(variants)
            .Select(variant => variant?.Value is { } value
                ? new ZWaveDeviceLookupVariant<T>(ParseCondition(variant.If), convert(value, field))
                : throw Invalid("a text variant without value"))
            .ToArray();

    private InvalidOperationException Invalid(string problem) => new($"The device index entry {File} has {problem}.");

    private ZWaveDeviceCondition? ParseCondition(string? condition)
    {
        try
        {
            return condition is null ? null : ZWaveDeviceCondition.Parse(condition);
        }
        catch (FormatException exception)
        {
            throw new InvalidOperationException($"The device index entry {File} has an invalid condition.", exception);
        }
    }

    private ZWaveVersion ParseVersion(string? version)
        => ZWaveVersion.TryParse(version, out var parsed)
            ? parsed
            : throw new InvalidOperationException($"The device index entry {File} has the invalid firmware version '{version}'.");

    private string NonEmpty(string text, string field)
        => text.Length > 0 ? text : throw Invalid($"an empty {field}");

    private Uri ParseManualUrl(string text, string field)
        => ZWaveDeviceIndex.TryParseManualUrl(text, out var url) ? url : throw Invalid($"a {field} that is no http or https link");

    private ZWaveDeviceCommentLevel ParseLevel(string? level) => level switch
    {
        "info" => ZWaveDeviceCommentLevel.Info,
        "warning" => ZWaveDeviceCommentLevel.Warning,
        "error" => ZWaveDeviceCommentLevel.Error,
        _ => throw Invalid("an unknown comment level")
    };
}
