#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Empire.Core.Geometry;
using Godot;

namespace Empire.Presentation;

public sealed record CartoonTrail(float Width, float[][] Points);
public sealed record CartoonClearing(float[] Center, float[] Radius);
public sealed record CartoonGroundPatch(float[] Center, float[] Radius, string Color, bool Backdrop);

public sealed class CartoonGroundDocument
{
    public string Grass { get; init; } = "";
    public string Earth { get; init; } = "";
    public string Water { get; init; } = "";
    public string Path { get; init; } = "";
    public CartoonGroundPatch[] Patches { get; init; } = Array.Empty<CartoonGroundPatch>();
    public float RiverWidth { get; init; }
    public CartoonClearing[] Clearings { get; init; } = Array.Empty<CartoonClearing>();
    public Dictionary<string, string> SiteArt { get; init; } = new(StringComparer.Ordinal);
    public CartoonTrail[] Trails { get; init; } = Array.Empty<CartoonTrail>();
    public float[][] DecorativeRiver { get; init; } = Array.Empty<float[]>();
}

/// <summary>Cartoon ground and site bodies project canonical terrain; the board still owns picking and orders.</summary>
public partial class CartoonGroundView : BoardGroundView
{
    private const float GroundVerticalScale = .8f;
    private const float CartoonElevationStep = 20f;
    private Node2D? _authoredGround;
    private Node2D? _composition;
    private BoardProjection? _projection;
    private string[]? _tiles;
    private EnvironmentCatalog _environment = null!;
    private CartoonGroundDocument _art = null!;
    private ShadowCache _shadows = null!;
    private readonly List<TerrainDepthEntry> _depth = new();
    private readonly List<GroundSite> _sites = new();
    public override IReadOnlyList<string> Diagnostics => Array.Empty<string>();
    public override IReadOnlyList<TerrainDepthEntry> DepthEntries => _depth;
    public override IReadOnlyList<GroundSite> Sites => _sites;
    public static BoardGroundFactory Factory(CartoonGroundDocument art) => (rules, _) => new CartoonGroundView
    {
        Name = "CartoonGround", _environment = rules.Environment, _shadows = rules.Shadows, _art = art
    };

    public static BoardPlane Plane(Vector2 size, int minimumHeight, int maximumHeight) => new(
        Vector2.Right, new(0, GroundVerticalScale), new(0, Math.Max(0, maximumHeight) * CartoonElevationStep),
        new(size.X, size.Y * GroundVerticalScale + (Math.Max(0, maximumHeight) - Math.Min(0, minimumHeight)) * CartoonElevationStep), CartoonElevationStep);

    public override void ConfigureAuthoredGround(Node2D ground)
    {
        _authoredGround = ground;
        AddChild(ground);
    }

    public override Node2D DetachAuthoredGround()
    {
        var ground = _authoredGround ?? throw new InvalidOperationException("No authored ground.");
        ground.GetParent().RemoveChild(ground);
        _authoredGround = null;
        return ground;
    }

    public override void Render(BoardProjection projection, string[] tiles, int[] elevation, Vector2I size)
    {
        if (ReferenceEquals(_projection, projection) && _tiles is not null && _tiles.SequenceEqual(tiles))
            return;
        var logical = new CartoonField { Tiles = tiles, MapSize = size, Art = _art };
        var cliff = ResourceLoader.Load<Texture2D>(_art.Earth);
        var field = new CliffSurfaceMaterial(cliff, new Vector2(96, 96),
            projection.Faces.Select(face => face.HigherCell).ToHashSet());
        var replacement = new Node2D { Name = "CartoonComposition" };
        var backdrop = new CartoonField
        {
            Name = "CartoonBackdrop", Tiles = tiles, MapSize = size, Art = _art, Backdrop = true,
            Position = projection.Project(Vector2.Zero), Scale = new Vector2(1, GroundVerticalScale),
            ZAsRelative = false, ZIndex = -4096
        };
        replacement.AddChild(backdrop);
        replacement.AddChild(ProjectedGround.Create(new(projection, field), logical, size));
        if (_authoredGround is not null)
        {
            _authoredGround.GetParent().RemoveChild(_authoredGround);
            logical.AddChild(_authoredGround);
        }
        _depth.Clear();
        _sites.Clear();
        for (var index = 0; index < tiles.Length; index++)
        {
            if (!_art.SiteArt.TryGetValue(tiles[index], out var prop))
                continue;
            var cell = new Coord(index % size.X, index / size.X);
            var sprite = _environment.CreateSprite(prop, .85f, shadows: _shadows);
            sprite.Position = projection.CellContact(cell);
            replacement.AddChild(sprite);
            _depth.Add(new(sprite, projection.LogicalCellContact(cell), 1, new SpriteStandingVisual(sprite), cell));
            _sites.Add(new($"cartoon-site-{cell.X}-{cell.Y}", cell, true));
        }
        if (_composition is { } old)
        {
            RemoveChild(old);
            old.QueueFree();
        }
        AddChild(replacement);
        _composition = replacement;
        _tiles = tiles.ToArray();
        _projection = projection;
    }
}

internal partial class CartoonField : Node2D
{
    public string[] Tiles { get; init; } = Array.Empty<string>();
    public Vector2I MapSize { get; init; }
    public bool Backdrop { get; init; }
    public CartoonGroundDocument Art { get; init; } = null!;
    private Texture2D? _grass;
    private Texture2D? _water;
    private Texture2D? _path;

    public override void _Draw()
    {
        const float cell = BoardProjection.TileSize;
        var size = (Vector2)MapSize * cell;
        _grass ??= ResourceLoader.Load<Texture2D>(Art.Grass);
        TextureRepeat = TextureRepeatEnum.Enabled;
        var groundRect = new Rect2(Vector2.Zero, size);
        DrawTextureRect(_grass, Backdrop ? groundRect.Grow(_grass.GetWidth()) : groundRect, true);
        foreach (var patch in Art.Patches.Where(patch => patch.Backdrop == Backdrop))
        {
            var color = new Color(patch.Color);
            DrawColoredPolygon(OrganicEllipse(patch.Center, patch.Radius, 1.08f), new Color(color, .22f));
            DrawColoredPolygon(OrganicEllipse(patch.Center, patch.Radius, 1), new Color(color, .36f));
        }
        if (!Backdrop)
        {
            DrawTrails();
            return;
        }
        if (Art.DecorativeRiver.Length < 2)
            return;
        DrawRiver();
    }

    private void DrawRiver()
    {
        var course = Smooth(Art.DecorativeRiver.Select(CellPoint).ToArray(), 16);
        // One terrain ribbon supplies the bank silhouette and the clipped water material.
        DrawColoredPolygon(Ribbon(course, Art.RiverWidth + 15, 1.0f), new Color("#4a5935"));
        DrawColoredPolygon(Ribbon(course, Art.RiverWidth + 9, 1.0f), new Color("#a18c57"));
        DrawColoredPolygon(Ribbon(course, Art.RiverWidth + 3, 1.0f), new Color("#285e64"));
        var water = Ribbon(course, Art.RiverWidth, 1.0f);
        _water ??= ResourceLoader.Load<Texture2D>(Art.Water);
        DrawMaterial(water, _water);
    }

    private void DrawTrails()
    {
        var paths = Art.Trails.Select(trail => (Curve: Smooth(trail.Points.Select(CellPoint).ToArray(), 12), trail.Width)).ToArray();
        var clearings = Art.Clearings.Select(clearing => OrganicEllipse(clearing.Center, clearing.Radius, 1)).ToArray();
        _path ??= ResourceLoader.Load<Texture2D>(Art.Path);
        // Paint all path borders first so intersections read as continuous earth, not overlapping strips.
        foreach (var (curve, width) in paths)
        {
            DrawColoredPolygon(Ribbon(curve, width + 7, .6f), new Color("#b69a54"));
            DrawPathCaps(curve, (width + 7) / 2, new Color("#b69a54"));
        }
        foreach (var clearing in Art.Clearings)
            DrawColoredPolygon(OrganicEllipse(clearing.Center, clearing.Radius, 1.07f), new Color("#b69a54"));
        foreach (var (curve, width) in paths)
        {
            DrawMaterial(Ribbon(curve, width, .6f), _path);
            DrawMaterial(Disc(curve[0], width / 2), _path);
            DrawMaterial(Disc(curve[^1], width / 2), _path);
        }
        foreach (var clearing in clearings)
            DrawMaterial(clearing, _path);
        // Subtle sand freckles stay in the trail interior; no tactical-grid imitation.
        foreach (var (curve, width) in paths)
            for (var i = 3; i < curve.Length - 3; i += 8)
            {
                var normal = (curve[i + 1] - curve[i - 1]).Normalized().Orthogonal();
                var point = curve[i] + normal * (Mathf.Sin(i * 1.7f) * width * .24f);
                DrawCircle(point, 1.2f, new Color("#c7a361"), true, -1, true);
            }
    }

    private void DrawPathCaps(Vector2[] curve, float radius, Color color)
    {
        DrawCircle(curve[0], radius, color, true, -1, true);
        DrawCircle(curve[^1], radius, color, true, -1, true);
    }

    private static Vector2 CellPoint(float[] point) => new Vector2(point[0], point[1]) * BoardProjection.TileSize;

    private void DrawMaterial(Vector2[] points, Texture2D texture) =>
        DrawPolygon(points, new Color[] { Colors.White }, points.Select(point => point / texture.GetSize()).ToArray(), texture);

    private static Vector2[] Disc(Vector2 center, float radius) => Enumerable.Range(0, 32)
        .Select(i => center + Vector2.FromAngle(i * Mathf.Tau / 32) * radius).ToArray();

    private static Vector2[] OrganicEllipse(float[] centerCells, float[] radiusCells, float scale)
    {
        var center = CellPoint(centerCells);
        var radius = CellPoint(radiusCells) * scale;
        return Enumerable.Range(0, 40).Select(i =>
        {
            var angle = i * Mathf.Tau / 40;
            var irregular = 1 + .055f * Mathf.Sin(angle * 7 + 1) + .035f * Mathf.Cos(angle * 11);
            return center + new Vector2(Mathf.Cos(angle) * radius.X, Mathf.Sin(angle) * radius.Y) * irregular;
        }).ToArray();
    }

    private static Vector2[] Ribbon(Vector2[] points, float width, float roughness)
    {
        var left = new Vector2[points.Length];
        var right = new Vector2[points.Length];
        for (var i = 0; i < points.Length; i++)
        {
            var normal = (points[Math.Min(i + 1, points.Length - 1)] - points[Math.Max(0, i - 1)]).Normalized().Orthogonal();
            var variation = Mathf.Sin(i * .46f) * 2.2f + Mathf.Sin(i * .19f + 1.3f) * 3.2f;
            left[i] = points[i] + normal * (width / 2 + variation * roughness);
            right[i] = points[i] - normal * (width / 2 + (variation + Mathf.Cos(i * .39f)) * roughness);
        }
        return left.Concat(right.Reverse()).ToArray();
    }

    private static Vector2[] Smooth(Vector2[] points, int steps)
    {
        var result = new List<Vector2> { points[0] };
        for (var i = 0; i < points.Length - 1; i++)
            for (var j = 1; j <= steps; j++)
                result.Add(points[i].CubicInterpolate(points[i+1], points[Math.Max(0, i-1)], points[Math.Min(points.Length-1, i+2)], (float)j / steps));
        return result.ToArray();
    }
}
