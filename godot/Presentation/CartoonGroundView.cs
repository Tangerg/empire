#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Empire.Core.Geometry;
using Godot;

namespace Empire.Presentation;

public sealed record CartoonTrail(float Width, float[][] Points);

public sealed class CartoonGroundDocument
{
    public string Grass { get; init; } = "";
    public string Earth { get; init; } = "";
    public Dictionary<string, string> SiteArt { get; init; } = new(StringComparer.Ordinal);
    public CartoonTrail[] Trails { get; init; } = Array.Empty<CartoonTrail>();
    public float[][] DecorativeRiver { get; init; } = Array.Empty<float[]>();
}

/// <summary>Cartoon ground and site bodies project canonical terrain; the board still owns picking and orders.</summary>
public partial class CartoonGroundView : BoardGroundView
{
    private const float GroundVerticalScale = .8f;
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
        Vector2.Right, new(0, GroundVerticalScale), new(0, Math.Max(0, maximumHeight) * BoardProjection.HeightStep),
        new(size.X, size.Y * GroundVerticalScale + (Math.Max(0, maximumHeight) - Math.Min(0, minimumHeight)) * BoardProjection.HeightStep));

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

    public override void _Draw()
    {
        const float cell = BoardProjection.TileSize;
        var size = (Vector2)MapSize * cell;
        _grass ??= ResourceLoader.Load<Texture2D>(Art.Grass);
        TextureRepeat = TextureRepeatEnum.Enabled;
        var groundRect = new Rect2(Vector2.Zero, size);
        DrawTextureRect(_grass, Backdrop ? groundRect.Grow(_grass.GetWidth()) : groundRect, true);
        if (!Backdrop)
        {
            // Irregular grassy patches under the blocked rock walls and tree stands.
            for (var y = 0; y < MapSize.Y; y++)
                for (var x = 0; x < MapSize.X; x++)
                {
                    var tile = Tiles[y * MapSize.X + x];
                    if (tile is not ("forest" or "wall"))
                        continue;
                    var center = new Vector2((x + .5f) * cell, (y + .5f) * cell);
                    var shade = tile == "forest" ? new Color("#426b2d44") : new Color("#587e2b33");
                    DrawCircle(center, 22, shade, true, -1, true);
                }
        }
        if (!Backdrop)
        {
            foreach (var trail in Art.Trails)
                Trail(trail.Points.Select(point => new Vector2(point[0], point[1])).ToArray(), trail.Width);
            return;
        }
        if (Art.DecorativeRiver.Length < 2)
            return;
        var water = Art.DecorativeRiver.Select(point => new Vector2(point[0], point[1])).ToArray();
        var river = Smooth(water.Select(point => point * cell).ToArray(), 12);
        DrawPolyline(river, new Color("#694a35"), 61, true);
        DrawPolyline(river, new Color("#e9cc75"), 54, true);
        DrawPolyline(river, new Color("#126f81"), 47, true);
        DrawPolyline(river, new Color("#279eac"), 36, true);
        for (var i = 5; i < river.Length - 5; i += 9)
        {
            var p = river[i] + new Vector2(i % 2 == 0 ? -9 : 9, 0);
            DrawLine(p - new Vector2(6, 2), p + new Vector2(6, 2), new Color("#a1e3c0"), 1.7f, true);
        }
    }

    private void Trail(Vector2[] cells, float width)
    {
        var path = Smooth(cells.Select(point => point * BoardProjection.TileSize).ToArray(), 8);
        DrawPolyline(path, new Color("#ab8c46a0"), width + 4, true);
        DrawPolyline(path, new Color("#e2b96c"), width, true);
        for (var i = 2; i < path.Length - 1; i += 4)
        {
            var normal = (path[i + 1] - path[i - 1]).Normalized().Orthogonal();
            var edge = path[i] + normal * ((i % 3 == 0 ? -1 : 1) * (width / 2 - 2));
            DrawCircle(edge, 2.4f + i % 3, new Color("#ddaf62"), true, -1, true);
        }
        foreach (var point in new[] { path[0], path[^1] })
            DrawCircle(point, width / 2, new Color("#e2b96c"), true, -1, true);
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
