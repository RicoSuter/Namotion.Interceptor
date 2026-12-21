using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Xml.Linq;

namespace Namotion.ZWave.Generator.Model;

/// <summary>
/// Follows the fields of the STRUCT_BYTE parameters and the size masks of a command across its versions. A field of an
/// older version matches the field of the latest version whose bits it shares, ignoring reserved fields, so a field may
/// gain bits in a later version but never lose or move them, and a size mask may only grow. Fields are matched by their
/// bits rather than their keys, as the keys shift when a field is inserted (Multilevel Switch Start Level Change).
/// </summary>
internal static class VersionHistory
{
    private sealed record VersionElements(byte Version, IReadOnlyDictionary<string, XElement> Elements);

    /// <summary>
    /// Sets the minimum version and the masks of every field, or returns the reason why an older version does not fit the latest.
    /// </summary>
    public static bool TryApply(
        IReadOnlyList<ParameterModel> parameters,
        IReadOnlyList<(byte Version, XElement Command)> history,
        out IReadOnlyList<ParameterModel> result,
        [NotNullWhen(false)] out string? reason)
    {
        var versions = history.Select(entry => new VersionElements(entry.Version, LayoutBuilder.GetParameterElements(entry.Command))).ToList();
        result = parameters;
        reason = FindWiderSizeMask(versions);
        if (reason is not null)
        {
            return false;
        }

        var applied = new List<ParameterModel>(parameters.Count);
        foreach (var parameter in parameters)
        {
            switch (parameter)
            {
                case StructByteParameter structByte:
                    if (!TryApplyFields(structByte, Path(structByte.Key), versions, out var fields, out reason))
                    {
                        return false;
                    }

                    applied.Add(structByte with { Fields = fields });
                    break;
                case GroupParameter group:
                    if (!TryApplyGroupFields(group, versions, out var appliedGroup, out reason))
                    {
                        return false;
                    }

                    applied.Add(appliedGroup);
                    break;
                default:
                    applied.Add(parameter);
                    break;
            }
        }

        result = applied;
        return true;
    }

    private static string Path(int key) => key.ToString(CultureInfo.InvariantCulture);

    private static string? FindWiderSizeMask(List<VersionElements> versions)
    {
        var latest = versions[^1];
        foreach (var older in versions[..^1])
        {
            foreach (var (path, element) in older.Elements)
            {
                if (latest.Elements.TryGetValue(path, out var latestElement) && IsWider(older, path, element, latestElement))
                {
                    return $"The size mask of '{XmlValues.Text(latestElement, "name")}' in version {older.Version} is not contained in the one of version {latest.Version}.";
                }
            }
        }

        return null;
    }

    // An older integer in place of the STRUCT_BYTE that holds a size may have a wider size mask, as it has no fields to
    // compare. This exception exists for one command: Notification Report version 2 counts its event parameters in a
    // whole byte, which version 3 narrows to the Event Parameters Length field (0x1F).
    private static bool IsWider(VersionElements older, string path, XElement element, XElement latestElement)
    {
        if (LayoutBuilder.GetSizeReference(element) is not { } olderSize
            || LayoutBuilder.GetSizeReference(latestElement) is not { } latestSize
            || (olderSize.Mask & ~latestSize.Mask) == 0)
        {
            return false;
        }

        return older.Elements.TryGetValue(SiblingPath(path, olderSize.Offset), out var sizeElement) && XmlValues.OptionalText(sizeElement, "type") == "STRUCT_BYTE";
    }

    private static string SiblingPath(string path, int offset)
    {
        var separator = path.LastIndexOf('.');
        return (separator < 0 ? "" : path[..(separator + 1)]) + Path(offset);
    }

    // A group entry is encoded without a version, so its fields must be the same in every version.
    private static bool TryApplyGroupFields(GroupParameter group, List<VersionElements> versions, out GroupParameter result, [NotNullWhen(false)] out string? reason)
    {
        result = group;
        reason = null;
        var firstVersion = versions.First(version => version.Elements.ContainsKey(Path(group.Key))).Version;
        var parameters = new List<ParameterModel>(group.Parameters.Count);
        foreach (var parameter in group.Parameters)
        {
            if (parameter is not StructByteParameter structByte)
            {
                parameters.Add(parameter);
                continue;
            }

            if (!TryApplyFields(structByte, $"{Path(group.Key)}.{Path(structByte.Key)}", versions, out var fields, out reason))
            {
                return false;
            }

            var changing = fields.FirstOrDefault(field =>
                !ZWaveNames.IsReserved(field.XmlName) && (field.VersionMasks is not [{ } single] || single.Version != firstVersion));
            if (changing is not null)
            {
                reason = $"The field '{changing.XmlName}' of '{structByte.XmlName}' in group '{group.XmlName}' changes between versions.";
                return false;
            }

            parameters.Add(structByte with { Fields = fields });
        }

        result = group with { Parameters = parameters };
        return true;
    }

    private static bool TryApplyFields(
        StructByteParameter structByte,
        string path,
        List<VersionElements> versions,
        out IReadOnlyList<FieldModel> fields,
        [NotNullWhen(false)] out string? reason)
    {
        fields = structByte.Fields;
        if (!TryCollectMasks(structByte, path, versions, out var masks, out reason))
        {
            return false;
        }

        var result = new List<FieldModel>(structByte.Fields.Count);
        foreach (var field in structByte.Fields)
        {
            if (!masks.TryGetValue(field, out var history))
            {
                result.Add(field);
            }
            else if (TryGetRuns(history, out var runs, out var missingVersion))
            {
                result.Add(field with { MinimumVersion = runs[0].Version, VersionMasks = runs });
            }
            else
            {
                reason = $"The field '{field.XmlName}' of '{structByte.XmlName}' is missing in version {missingVersion} after an earlier version had it.";
                return false;
            }
        }

        fields = result;
        return true;
    }

    private static bool TryCollectMasks(
        StructByteParameter structByte,
        string path,
        List<VersionElements> versions,
        out Dictionary<FieldModel, List<(byte Version, byte? Mask)>> masks,
        [NotNullWhen(false)] out string? reason)
    {
        var latestFields = structByte.Fields.Where(field => !ZWaveNames.IsReserved(field.XmlName)).ToList();
        masks = latestFields.ToDictionary(field => field, _ => new List<(byte Version, byte? Mask)>());
        var integerVersions = new List<(byte Version, bool IsReserved)>();
        foreach (var version in versions)
        {
            if (!version.Elements.TryGetValue(path, out var element))
            {
                continue;
            }

            if (XmlValues.OptionalText(element, "type") != "STRUCT_BYTE")
            {
                integerVersions.Add((version.Version, ZWaveNames.IsReserved(XmlValues.Text(element, "name"))));
                continue;
            }

            var olderFields = LayoutBuilder.BuildFields(element).Where(field => !ZWaveNames.IsReserved(field.XmlName)).ToList();
            if (FindMisfit(olderFields, latestFields) is { } misfit)
            {
                reason = $"The field '{misfit.XmlName}' of '{structByte.XmlName}' in version {version.Version} does not fit the fields of version {versions[^1].Version}.";
                return false;
            }

            AddMasks(masks, olderFields, version.Version, integerVersions);
            integerVersions.Clear();
        }

        reason = null;
        return true;
    }

    // An older integer in place of the STRUCT_BYTE carries only the value of the field at bit 0, with the mask that field
    // has in the next version, unless the integer is reserved. The other fields get no mask for it, so they start later.
    private static void AddMasks(
        Dictionary<FieldModel, List<(byte Version, byte? Mask)>> masks,
        List<FieldModel> olderFields,
        byte version,
        List<(byte Version, bool IsReserved)> integerVersions)
    {
        foreach (var (field, history) in masks)
        {
            var mask = olderFields.FirstOrDefault(older => (older.Mask & field.Mask) != 0)?.Mask;
            var integerMask = (field.Mask & 0x01) != 0 ? mask : null;
            foreach (var (integerVersion, isReserved) in integerVersions)
            {
                history.Add((integerVersion, isReserved ? null : integerMask));
            }

            history.Add((version, mask));
        }
    }

    // Each older field lies within one latest field that no other older field shares, starting at the same bit, or only
    // within bits the latest version reserves (Firmware Update MD Get names them "zero" in older versions).
    private static FieldModel? FindMisfit(List<FieldModel> olderFields, List<FieldModel> latestFields)
    {
        var matched = new HashSet<FieldModel>(ReferenceEqualityComparer.Instance);
        foreach (var older in olderFields)
        {
            var overlapping = latestFields.Where(latest => (latest.Mask & older.Mask) != 0).ToList();
            if (overlapping.Count > 1 || (overlapping is [var match] && !Fits(older, match, matched)))
            {
                return older;
            }
        }

        return null;
    }

    private static bool Fits(FieldModel older, FieldModel latest, HashSet<FieldModel> matched)
        => (older.Mask & ~latest.Mask) == 0 && older.Shift == latest.Shift && matched.Add(latest);

    private static bool TryGetRuns(List<(byte Version, byte? Mask)> history, out List<FieldVersionMask> runs, out byte missingVersion)
    {
        runs = [];
        missingVersion = 0;
        foreach (var (version, mask) in history.SkipWhile(entry => entry.Mask is null))
        {
            if (mask is not { } value)
            {
                missingVersion = version;
                return false;
            }

            if (runs.Count == 0 || runs[^1].Mask != value)
            {
                runs.Add(new FieldVersionMask(version, value));
            }
        }

        return true;
    }
}
