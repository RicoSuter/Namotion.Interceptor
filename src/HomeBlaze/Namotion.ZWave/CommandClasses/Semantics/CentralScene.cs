using System.Collections.Immutable;

namespace Namotion.ZWave.CommandClasses;

public sealed partial record CentralSceneNotification
{
    /// <summary>Gets how often the key was pressed (1 to 5), or null when the key was held down or released.</summary>
    public int? PressCount => KeyAttributes switch
    {
        CentralSceneKeyAttributes.KeyPressed1Time => 1,
        CentralSceneKeyAttributes.KeyPressed2Times => 2,
        CentralSceneKeyAttributes.KeyPressed3Times => 3,
        CentralSceneKeyAttributes.KeyPressed4Times => 4,
        CentralSceneKeyAttributes.KeyPressed5Times => 5,
        _ => null
    };
}

// Payload: supported scenes, then (version 2 and later) a properties byte (0x01 identical, 0x06 bytes per bit mask,
// 0x80 slow refresh support) and the key attribute bit masks: one for all scenes when identical, else one per scene.
public sealed partial record CentralSceneSupportedReport
{
    private const byte IdenticalFlag = 0x01;
    private const byte BitMaskLengthMask = 0x06;
    private const byte SlowRefreshSupportFlag = 0x80;

    /// <summary>Gets the number of scenes, or null when the payload is empty.</summary>
    public byte? SupportedScenes => Payload.Length >= 1 ? Payload.Span[0] : null;

    /// <summary>Gets whether every scene supports the same key attributes.</summary>
    public bool AreKeyAttributesIdentical => Payload.Length >= 2 && (Payload.Span[1] & IdenticalFlag) != 0;

    /// <summary>Gets whether the device supports Slow Refresh.</summary>
    public bool IsSlowRefreshSupported => Payload.Length >= 2 && (Payload.Span[1] & SlowRefreshSupportFlag) != 0;

    /// <summary>
    /// Gets the key attributes a scene (1 to <see cref="SupportedScenes"/>) supports; empty when the report does not
    /// list them (version 1), is truncated, or the scene is out of range.
    /// </summary>
    public ImmutableArray<CentralSceneKeyAttributes> GetSupportedKeyAttributes(int scene)
    {
        var payload = Payload.Span;
        if (payload.Length < 2 || scene < 1 || scene > payload[0])
        {
            return [];
        }

        var maskLength = (payload[1] & BitMaskLengthMask) >> 1;
        var offset = 2 + (AreKeyAttributesIdentical ? 0 : (scene - 1) * maskLength);
        if (maskLength == 0 || payload.Length < offset + maskLength)
        {
            return [];
        }

        return [.. ZWaveBitMask.GetSetBits(payload.Slice(offset, maskLength), 0).Select(attribute => (CentralSceneKeyAttributes)attribute)];
    }
}
