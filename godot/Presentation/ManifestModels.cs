#nullable enable
using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Empire.Presentation;

public sealed class AssetManifest
{
    public int Schema
    {
        get; init;
    }
    public int LogicalTileSize
    {
        get; init;
    }
    public List<AssetRecord> Assets { get; init; } = new();
    public Dictionary<string, ActorClipRecord> ActorClips { get; init; } = new();
}

public sealed class SceneActorArt
{
    public int[]? PortraitRegion { get; init; }
    public Dictionary<string, string> Portraits { get; init; } = new(StringComparer.Ordinal);
    public List<AssetRecord> Assets { get; init; } = new();
    public Dictionary<string, SharedActorAppearance> SharedAppearances { get; init; } = new();
    public Dictionary<string, ActorClipRecord> ActorClips { get; init; } = new();
    public Dictionary<string, UnitArtBinding> Units { get; init; } = new();
    public Dictionary<string, ActorArtBinding> Actors { get; init; } = new();
}

public sealed record SharedActorAppearance(string TopicId, string SourceAppearanceId);

public sealed class ActorClipRecord
{
    public bool ShowAccent { get; init; } = true;
    public string Unit { get; init; } = "";
    public ActorDeathRecord? Death
    {
        get; init;
    }
    public double? ReleaseMs
    {
        get; init;
    }
    public string? AppearanceId
    {
        get; init;
    }
    public ActorClipFrameRecord[] Frames { get; init; } = Array.Empty<ActorClipFrameRecord>();
}

public sealed class ActorDeathRecord
{
    public string Mode { get; init; } = "";
    public double? FadeMs
    {
        get; init;
    }
}

public sealed class ActorClipFrameRecord
{
    public string Frame { get; init; } = "";
    public double Span
    {
        get; init;
    }
}

public sealed class AssetRecord
{
    public string? AssetId
    {
        get; init;
    }
    public string? Id
    {
        get; init;
    }
    public string TopicId { get; init; } = "";
    public string? Category
    {
        get; init;
    }
    public string ResourcePath { get; init; } = "";
    public int Width
    {
        get; init;
    }
    public int Height
    {
        get; init;
    }
    public int? FrameWidth
    {
        get; init;
    }
    public int? FrameHeight
    {
        get; init;
    }
    public int? Frames
    {
        get; init;
    }
    public string[]? FrameOrder
    {
        get; init;
    }
    public string[]? StateOrder
    {
        get; init;
    }
    public double? Fps
    {
        get; init;
    }
    public bool? Loop
    {
        get; init;
    }
    public string? BlendMode
    {
        get; init;
    }
    public double[]? Anchor
    {
        get; init;
    }
    public string TextureFilter { get; init; } = "nearest";
    public int[][]? FrameRegions
    {
        get; init;
    }
    public double[][]? FrameAnchors
    {
        get; init;
    }
    public double[]? GroundFront
    {
        get; init;
    }
    public int[]? Footprint
    {
        get; init;
    }
    public double PixelDensity
    {
        get; init;
    }
    public int PhysicalWidth
    {
        get; init;
    }
    public int PhysicalHeight
    {
        get; init;
    }
    public bool PreserveAuthoredPalette
    {
        get; init;
    }
    public double PresentationScale { get; init; } = 1;
}

public sealed class UnitArtBinding
{
    public string TopicId { get; init; } = "";
    public Dictionary<string, string> ActionClips { get; init; } = new();
    public string? AppearanceId
    {
        get; init;
    }
}

public sealed class ActorArtBinding
{
    public string ExpectedUnitType { get; init; } = "";
    public UnitArtBinding UnitArt { get; init; } = new();
}

public sealed class MapStructureArtBinding
{
    public string TopicId { get; init; } = "";
    public string? PresentationId
    {
        get; init;
    }
}

public sealed class ActorActionRecord
{
    public string Action { get; init; } = "";
    public string Motion { get; init; } = "";
}

public sealed class ArtBindings
{
    [JsonPropertyName("CANDIDATE_01_ABILITY_ACTION")]
    public Dictionary<string, ActorActionRecord> AbilityActions { get; init; } = new();
    [JsonPropertyName("CANDIDATE_01_WEAPON_ACTION")]
    public Dictionary<string, ActorActionRecord> WeaponActions { get; init; } = new();
    [JsonPropertyName("CANDIDATE_01_UNIT_ART")]
    public Dictionary<string, UnitArtBinding> Units { get; init; } = new();
    [JsonPropertyName("CANDIDATE_01_ACTOR_ART")]
    public Dictionary<string, ActorArtBinding> Actors { get; init; } = new();
    [JsonPropertyName("CANDIDATE_01_MAP_STRUCTURE_ART")]
    public Dictionary<string, MapStructureArtBinding> MapStructures { get; init; } = new();
    [JsonPropertyName("CANDIDATE_01_STRUCTURE_ART")]
    public Dictionary<string, StructureArtBinding> Structures { get; init; } = new();
    [JsonPropertyName("CANDIDATE_01_WEAPON_FX")]
    public Dictionary<string, string> WeaponEffects { get; init; } = new();
    [JsonPropertyName("CANDIDATE_01_HEAL_FX")]
    public string? HealEffect
    {
        get; init;
    }
}

public sealed class EnvironmentManifest
{
    public string SchemaVersion { get; init; } = "";
    public int LogicalTileSize
    {
        get; init;
    }
    public bool RuntimeReady
    {
        get; init;
    }
    public List<EnvironmentAtlasRecord> Atlases { get; init; } = new();
}

public sealed class EnvironmentAtlasRecord
{
    public string Id { get; init; } = "";
    public string Png { get; init; } = "";
    public string? Png2x
    {
        get; init;
    }
    public string? ResourcePath
    {
        get; init;
    }
    public double? PixelDensity
    {
        get; init;
    }
    public string TextureFilter { get; init; } = "nearest";
    public int Columns
    {
        get; init;
    }
    public int Rows
    {
        get; init;
    }
    public int CellWidth
    {
        get; init;
    }
    public int CellHeight
    {
        get; init;
    }
    public int ComponentCount
    {
        get; init;
    }
    public string TileMode { get; init; } = "";
    public string? CellIndex
    {
        get; init;
    }
    public int VariantsPerMask { get; init; } = 1;
    public int[] MaskOrder { get; init; } = Array.Empty<int>();
    public double[]? Anchor
    {
        get; init;
    }
    public List<EnvironmentCellRecord> Cells { get; init; } = new();
}

public sealed class EnvironmentCellRecord
{
    public string Id { get; init; } = "";
    public int? Index
    {
        get; init;
    }
    public double[]? Anchor
    {
        get; init;
    }
    public double[]? GroundFront
    {
        get; init;
    }
    public int[]? Footprint
    {
        get; init;
    }
    public double PresentationScale { get; init; } = 1;
}

public enum StructureVisualState
{
    Normal, Captured, Damaged, Disabled, Destroyed
}

public sealed record AssetFrameBinding
{
    public required string TopicId
    {
        get; init;
    }
    public required string Frame
    {
        get; init;
    }
}

public sealed record StructureArtBinding
{
    public required string DepthRole
    {
        get; init;
    }

    public BoardDepthLayer Depth => DepthRole switch
    {
        "surface" => BoardDepthLayer.Surface,
        "standing" => BoardDepthLayer.Standing,
        _ => throw new InvalidOperationException($"Invalid structure art depth role: {DepthRole}.")
    };

    public required AssetFrameBinding Normal
    {
        get; init;
    }
    public required AssetFrameBinding Captured
    {
        get; init;
    }
    public required AssetFrameBinding Damaged
    {
        get; init;
    }
    public required AssetFrameBinding Disabled
    {
        get; init;
    }
    public required AssetFrameBinding Destroyed
    {
        get; init;
    }

    public AssetFrameBinding FrameFor(StructureVisualState state) => state switch
    {
        StructureVisualState.Normal => Normal,
        StructureVisualState.Captured => Captured,
        StructureVisualState.Damaged => Damaged,
        StructureVisualState.Disabled => Disabled,
        StructureVisualState.Destroyed => Destroyed,
        _ => throw new ArgumentOutOfRangeException(nameof(state))
    };
}

public sealed record FerrySceneArt(float[] Foot, string Unlit, string Lit, string Glow, string AnswerCloth);

public sealed record BattleMarkerArt(string Done, string Facing, string Objective, string Evidence, string Fallen, string Transport,
    string? MovePin = null, string? UnitCue = null);
public sealed record BattleSceneArt(string Slash, string Impact, string Healing, string OwnerStandard, BattleMarkerArt? Markers = null, int? ImpactNumberPixels = null);

public sealed class AuthoredScene
{
    public string? CartoonGroundPath { get; init; }
    public string? PixelGroundPath { get; init; }
    public string? BackdropPath { get; init; }
    public string? BackdropGradePath { get; init; }
    public bool OccludedMovePins { get; init; }
    public bool ProjectedMoveStops { get; init; }
    public bool ContextualOcclusionCues { get; init; }
    public string? StageLensPath { get; init; }
    public string? AudioScenePath { get; init; }
    public string? LanternTrigger { get; init; }
    public FerrySceneArt? FerryArt { get; init; }
    public BattleSceneArt? BattleArt { get; init; }
    public int[]? BackdropRegion { get; init; }
    public string? ActorArtPath { get; init; }
    public string? BoardDecorationPath { get; init; }

    public string? MiniatureScenePath
    {
        get; init;
    }

    public string? HudPresentationPath
    {
        get; init;
    }
    public string SchemaVersion { get; init; } = "";
    public string LevelId { get; init; } = "";
    public string Title { get; init; } = "";
    public bool RuntimeReady
    {
        get; init;
    }
    public int[] MapSize { get; init; } = Array.Empty<int>();
    public string? PaintedGroundPath
    {
        get; init;
    }
    public string? AssembledGroundPath
    {
        get; init;
    }
    public int[]? OpeningFocus
    {
        get; init;
    }
    public double? OpeningZoom { get; init; }
    public CameraPoint? OpeningSpan { get; init; }
    public double? ZoomLimit { get; init; }
    public List<AuthoredPlacement> Placements { get; init; } = new();
    private List<FramePlacement> _framePlacements = new();
    [System.Text.Json.Serialization.JsonIgnore]
    public bool HasAuthoredFramePlacements
    {
        get; private set;
    }
    public List<FramePlacement> FramePlacements
    {
        get => _framePlacements;
        init
        {
            _framePlacements = value ?? throw new InvalidOperationException("Authored frame placements cannot be null.");
            HasAuthoredFramePlacements = true;
        }
    }
    public double[][] GroundOutline { get; init; } = Array.Empty<double[]>();
    public RoadCorridorProfile? RoadCorridor
    {
        get; init;
    }
    public RiverProfile? River
    {
        get; init;
    }
    public List<AuthoredZone> Zones { get; init; } = new();

    public static AuthoredScene Load(string path) =>
        PresentationJson.Load<AuthoredScene>(path);
}

public sealed class AuthoredZone
{
    public string Id { get; init; } = "";
    public int[] Bounds { get; init; } = Array.Empty<int>();
    public string[] AuthoredTerrainScenery { get; init; } = Array.Empty<string>();
    public string[] AuthoredTerrainSurface { get; init; } = Array.Empty<string>();
}

public sealed class AuthoredPlacement
{
    public string? Id
    {
        get; init;
    }
    public string? TopicId
    {
        get; init;
    }
    public double X
    {
        get; init;
    }
    public double Y
    {
        get; init;
    }
    public string Layer { get; init; } = "under-units";
    public double Scale { get; init; } = 1;
    public bool Flip
    {
        get; init;
    }
    public double Opacity { get; init; } = 1;
    public string? Tint { get; init; }
    public bool StandingShadow
    {
        get; init;
    }
}

public sealed class FramePlacement
{
    public required string Layer
    {
        get; init;
    }
    public string Id { get; init; } = "";
    public double[] Contact { get; init; } = Array.Empty<double>();
    public double Scale { get; init; } = 1;
    public bool Flip
    {
        get; init;
    }
}

public static class PresentationJson
{
    public static T Load<T>(string path)
    {
        using var file = Godot.FileAccess.Open(path, Godot.FileAccess.ModeFlags.Read);
        if (file is null)
            throw new InvalidOperationException($"Cannot read presentation document {path}: {Godot.FileAccess.GetOpenError()}");
        var text = file.GetAsText();
        if (typeof(System.Text.Json.Nodes.JsonNode).IsAssignableFrom(typeof(T)))
            return (T)(object)(Empire.Core.Determinism.EcmaJson.Parse(text) ?? throw new InvalidOperationException($"Empty presentation document: {path}"));
        return JsonSerializer.Deserialize<T>(text,
            new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase })
            ?? throw new InvalidOperationException($"Empty presentation document: {path}");
    }
}
