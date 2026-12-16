using System.Text.Json.Serialization;

namespace Empire.Presentation.Tactical;

/// <summary>Optional authored chrome only. Tactical rows, intents and camera geometry keep their existing owners.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record TacticalHudPresentation
{
    [JsonRequired]
    public int Schema { get; init; } = 1;
    [JsonRequired]
    public bool CompactHeaders
    {
        get; init;
    }
    public bool PlainSurfaces
    {
        get; init;
    }
    public bool PixelChrome { get; init; }
    public bool NativeHud { get; init; }
    public bool TranslucentFieldChrome { get; init; }
    public bool PortraitStage { get; init; }
    public bool SplitExchange { get; init; }
    public string? NumericFontPath { get; init; }
    public bool InlaidChrome { get; init; }
    public bool PartyAlignedReceipts { get; init; }
    public bool TerrainContext { get; init; }
    public string[] ConfirmSingleTargetAbilities { get; init; } = [];
    public string? IconOverridesPath { get; init; }
    public string? FrameArtPath { get; init; }
    public string? PassBadgeArtPath { get; init; }
    public static TacticalHudPresentation Default { get; } = new();

    public static TacticalHudPresentation Resolve(AuthoredScene scene)
    {
        if (scene.HudPresentationPath is not { } path)
            return Default;
        var document = PresentationJson.Load<TacticalHudPresentation>(path);
        if (document.Schema != 1)
            throw new InvalidOperationException("Unsupported tactical HUD presentation schema.");
        if ((document.PartyAlignedReceipts || document.TerrainContext) && !document.PixelChrome)
            throw new InvalidOperationException("The contextual pixel HUD requires the pixel chrome.");
        if (document.InlaidChrome && !(document.PixelChrome && document.PlainSurfaces))
            throw new InvalidOperationException("Inlaid plates require plain pixel chrome.");
        if (document.SplitExchange && !document.PortraitStage)
            throw new InvalidOperationException("A split exchange requires the portrait stage.");
        if (document.PortraitStage && !document.TranslucentFieldChrome)
            throw new InvalidOperationException("The portrait stage requires the translucent field HUD.");
        if (document.TranslucentFieldChrome && !(document.InlaidChrome && document.NativeHud))
            throw new InvalidOperationException("Translucent field chrome requires native inlaid controls.");
        if (document.ConfirmSingleTargetAbilities is not { } abilities
            || abilities.Any(string.IsNullOrWhiteSpace) || abilities.Distinct(StringComparer.Ordinal).Count() != abilities.Length
            || abilities.Length > 0 && !document.InlaidChrome)
            throw new InvalidOperationException("Explicit target confirmation requires unique ability keys and the inlaid preview controls.");
        return document;
    }
}
