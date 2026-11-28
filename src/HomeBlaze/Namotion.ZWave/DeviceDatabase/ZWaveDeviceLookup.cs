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
    /// The index has another format version or invalid content: a null element, a missing name, label or text, a duplicate
    /// manufacturer ID, or an invalid firmware version or condition.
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
    private readonly ZWaveDeviceLookupVariant<string?>[] _description;
    private readonly ZWaveDeviceLookupVariant<string?>[] _inclusion;
    private readonly ZWaveDeviceLookupVariant<string?>[] _exclusion;
    private readonly ZWaveDeviceLookupVariant<string?>[] _reset;
    private readonly ZWaveDeviceLookupVariant<string?>[] _wakeUp;
    private readonly ZWaveDeviceLookupVariant<Uri?>[] _manual;
    private readonly ZWaveDeviceLookupVariant<ZWaveDeviceComment>[] _comments;

    // The comments of an entry without conditional comments, built once instead of on every lookup.
    private readonly ImmutableArray<ZWaveDeviceComment> _fixedComments;

    /// <exception cref="InvalidOperationException">
    /// The entry has no manufacturer, no or an empty label, a null element or text, or an invalid firmware version or condition.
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
        _label = Variants(entry.Label, NonEmptyLabel);
        _description = Variants(entry.Description, EmptyAsNull);
        _inclusion = Variants(entry.Inclusion, EmptyAsNull);
        _exclusion = Variants(entry.Exclusion, EmptyAsNull);
        _reset = Variants(entry.Reset, EmptyAsNull);
        _wakeUp = Variants(entry.WakeUp, EmptyAsNull);
        _manual = Variants(entry.Manual, ParseManualUrl);
        _comments = ZWaveDeviceLookup.OrEmpty(entry.Comments)
            .Select(comment => comment?.Text is { } text
                ? new ZWaveDeviceLookupVariant<ZWaveDeviceComment>(ParseCondition(comment.If), new ZWaveDeviceComment(ParseLevel(comment.Level), text))
                : throw Invalid("a comment without text"))
            .ToArray();
        _fixedComments = _comments.Any(comment => comment.Condition is not null)
            ? default
            : _comments.Select(comment => comment.Value).ToImmutableArray();
        if (_label.Length == 0)
        {
            throw Invalid("no label");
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
            // A device always has a label: when no variant holds, the first one stands in.
            Select(_label, context) ?? _label[0].Value,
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

    private ZWaveDeviceLookupVariant<T>[] Variants<T>(IReadOnlyList<ZWaveDeviceIndexVariant>? variants, Func<string, T> convert)
        => ZWaveDeviceLookup.OrEmpty(variants)
            .Select(variant => variant?.Value is { } value
                ? new ZWaveDeviceLookupVariant<T>(ParseCondition(variant.If), convert(value))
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

    // zwave-js drops an empty metadata text, also when it is the variant that applies; an empty description is treated alike.
    private static string? EmptyAsNull(string text) => text.Length == 0 ? null : text;

    private string NonEmptyLabel(string label)
        => label.Length > 0 ? label : throw Invalid("an empty label");

    // Only web links: Uri also takes a rooted path as an absolute file URI on Unix, which no manual link is.
    private static Uri? ParseManualUrl(string text)
        => Uri.TryCreate(text, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp) ? uri : null;

    private static ZWaveDeviceCommentLevel ParseLevel(string? level) => level switch
    {
        "warning" => ZWaveDeviceCommentLevel.Warning,
        "error" => ZWaveDeviceCommentLevel.Error,
        _ => ZWaveDeviceCommentLevel.Info
    };
}
