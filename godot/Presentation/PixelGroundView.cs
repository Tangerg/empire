#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Empire.Core.Geometry;
using Godot;

namespace Empire.Presentation;

public sealed record PixelTrail(float Width, float[][] Points);
public sealed class PixelGroundDocument
{
    public string Grass { get; init; } = "";
    public string Forest { get; init; } = "";
    public string Earth { get; init; } = "";
    public string Stone { get; init; } = "";
    public string Cliff { get; init; } = "";
    public string Water { get; init; } = "";
    public string Bridge { get; init; } = "";
    public string BridgeStructure { get; init; } = "";
    public string BridgeFront { get; init; } = "";
    public PixelTrail[] Trails { get; init; } = [];
    public Dictionary<string, string> SiteArt { get; init; } = new(StringComparer.Ordinal);
}

public partial class PixelGroundView : BoardGroundView
{
    private Node2D? _authoredGround;
    private Node2D? _composition;
    private BoardProjection? _projection;
    private string[]? _tiles;
    private PixelGroundDocument _art = null!;
    private EnvironmentCatalog _environment = null!;
    private readonly List<TerrainDepthEntry> _depth = [];
    private readonly List<GroundSite> _sites = [];
    public override IReadOnlyList<string> Diagnostics => Array.Empty<string>();
    public override IReadOnlyList<TerrainDepthEntry> DepthEntries => _depth;
    public override IReadOnlyList<GroundSite> Sites => _sites;

    public static BoardPlane Plane(Vector2 size, int minimumHeight, int maximumHeight)
    {
        const float step = 16;
        return new(new(.5f, .25f), new(-.5f, .25f),
            new(size.Y * .5f, Math.Max(0, maximumHeight) * step),
            new((size.X + size.Y) * .5f, (size.X + size.Y) * .25f
                + (Math.Max(0, maximumHeight) - Math.Min(0, minimumHeight)) * step), step);
    }

    public static BoardGroundFactory Factory(PixelGroundDocument art) => (rules, _) => new PixelGroundView
    {
        Name = "PixelGround", _art = art, _environment = rules.Environment
    };

    public override void ConfigureAuthoredGround(Node2D ground)
    {
        if (_authoredGround is not null || ground.GetParent() is not null)
            throw new InvalidOperationException("Expected one detached authored ground.");
        _authoredGround = ground;
        AddChild(ground);
    }

    public override Node2D DetachAuthoredGround()
    {
        var ground = _authoredGround ?? throw new InvalidOperationException("No authored ground.");
        ground.GetParent().RemoveChild(ground);
        _authoredGround = null;
        _projection = null;
        return ground;
    }

    public override void Render(BoardProjection projection, string[] tiles, int[] elevation, Vector2I size)
    {
        if (ReferenceEquals(_projection, projection) && _tiles is not null && _tiles.SequenceEqual(tiles))
            return;
        var field = new PixelField { Art = _art, Tiles = tiles.ToArray(), MapSize = size, Elevation = elevation.ToArray() };
        var cliff = new CliffSurfaceMaterial(GD.Load<Texture2D>(_art.Cliff), new Vector2(384, 64),
            projection.Faces.Select(face => face.HigherCell).ToHashSet());
        var next = new Node2D { Name = "PixelComposition" };
        var surface = ProjectedGround.Create(new(projection, cliff), field, size, pixelArt: true);
        var margin = new PixelField
        {
            Name = "PixelLandscapeMargin", Art = _art, Tiles = tiles.ToArray(), MapSize = size,
            Elevation = elevation.ToArray(), MarginOnly = true, Transform = projection.FlatGroundTransform,
            ZAsRelative = false, ZIndex = -4096
        };
        next.AddChild(margin);
        next.AddChild(surface);
        if (_authoredGround is { } ground)
        {
            ground.GetParent().RemoveChild(ground);
            field.AddChild(ground);
        }
        _sites.Clear();
        _depth.Clear();
        bool TileIs(int x, int y, string type) => x >= 0 && y >= 0 && x < size.X && y < size.Y && tiles[y * size.X + x] == type;
        var crossings = CrossingRenderer.Topology(size.X, size.Y, (x,y) => TileIs(x,y,"bridge"), (x,y) => TileIs(x,y,"plain"));
        var bridgeTexture = GD.Load<Texture2D>(_art.BridgeStructure);
        var bridgeFront = GD.Load<Texture2D>(_art.BridgeFront);
        foreach (var run in crossings.SelectMany(component => component.Runs))
        {
            if (!run.Horizontal || run.Length != 2)
                throw new InvalidOperationException("Pixel bridge art is registered to a two-cell horizontal crossing.");
            var sprite = new Sprite2D
            {
                Name = $"PixelBridge_{run.Start.X}_{run.Start.Y}", Texture = bridgeTexture,
                TextureFilter = TextureFilterEnum.Nearest, Position = projection.Project(run.Pivot),
                Scale = Vector2.One * .5f, Offset = new Vector2(0, bridgeTexture.GetHeight() * .02f)
            };
            next.AddChild(sprite);
            _depth.Add(new(sprite, run.Pivot - new Vector2(16, 16), 0));
            var front = new Sprite2D
            {
                Name = $"PixelBridgeFront_{run.Start.X}_{run.Start.Y}", Texture = bridgeFront,
                TextureFilter = TextureFilterEnum.Nearest, Position = sprite.Position, Offset = sprite.Offset, Scale = sprite.Scale
            };
            next.AddChild(front);
            _depth.Add(new(front, run.Pivot + new Vector2(31, 15), 0));
        }
        for (var i = 0; i < tiles.Length; i++)
        {
            if (!_art.SiteArt.TryGetValue(tiles[i], out var prop))
                continue;
            var cell = new Coord(i % size.X, i / size.X);
            var sprite = _environment.CreateSprite(prop);
            sprite.Position = projection.CellContact(cell);
            next.AddChild(sprite);
            var siteFootprint = Geometry2D.ConvexHull(projection.Triangles.Where(triangle => triangle.Cell == cell)
                .SelectMany(triangle => new[] { triangle.ProjectedA, triangle.ProjectedB, triangle.ProjectedC })
                .Select(point => point - sprite.Position).Distinct().ToArray());
            _depth.Add(new(sprite, projection.LogicalCellContact(cell), 1,
                new SpriteStandingVisual(sprite, localPointer: siteFootprint), cell));
            _sites.Add(new($"pixel-site-{cell.X}-{cell.Y}", cell, true));
        }
        if (_composition is { } old)
        {
            RemoveChild(old);
            old.QueueFree();
        }
        AddChild(next);
        _composition = next;
        _projection = projection;
        _tiles = tiles.ToArray();
    }
}

internal partial class PixelField : Node2D
{
    public PixelGroundDocument Art { get; init; } = null!;
    public string[] Tiles { get; init; } = [];
    public Vector2I MapSize { get; init; }
    public int[] Elevation { get; init; } = [];
    public bool MarginOnly { get; init; }
    private Texture2D? _grass, _forest, _earth, _stone, _water, _bridge;

    public override void _Draw()
    {
        const int cell = (int)BoardProjection.TileSize;
        const int pixel = 1;
        TextureFilter = TextureFilterEnum.Nearest;
        TextureRepeat = TextureRepeatEnum.Enabled;
        var grass = _grass ??= GD.Load<Texture2D>(Art.Grass);
        var forest = _forest ??= GD.Load<Texture2D>(Art.Forest);
        var earth = _earth ??= GD.Load<Texture2D>(Art.Earth);
        var stone = _stone ??= GD.Load<Texture2D>(Art.Stone);
        var water = _water ??= GD.Load<Texture2D>(Art.Water);
        var bridge = _bridge ??= GD.Load<Texture2D>(Art.Bridge);
        string Tile(int x, int y) => x < 0 || y < 0 || x >= MapSize.X || y >= MapSize.Y
            ? "c01.outside" : Tiles[y * MapSize.X + x];
        void Fill(Texture2D texture, Rect2 area, Color? tint = null)
        {
            // Retain material phase across adjacent cells, rather than restarting every tile.
            var sample = texture == bridge ? area : new Rect2(area.Position * 2, area.Size * 2);
            DrawTextureRectRegion(texture, area, sample, tint ?? Colors.White, false, false);
        }

        for (var y = 0; y < MapSize.Y; y++)
            for (var x = 0; x < MapSize.X; x++)
            {
                var type = Tile(x, y);
                var start = new Vector2(x * cell, y * cell);
                var area = new Rect2(start, new Vector2(cell, cell));
                if (type == "c01.outside")
                {
                    if (!MarginOnly) continue;
                    // The margin is a narrow organic landscape silhouette, not a second rectangular game board.
                    var adjacent = new List<Rect2>();
                    for (int dy = -2; dy <= 2; dy++)
                        for (int dx = -2; dx <= 2; dx++)
                            if (Tile(x + dx, y + dy) is not ("c01.outside" or "water"))
                                adjacent.Add(new Rect2(start + new Vector2(dx, dy) * cell, Vector2.One * cell));
                    if (adjacent.Count == 0) continue;
                    for (int py = 0; py < cell; py += 4)
                        for (int px = 0; px < cell; px += 4)
                        {
                            var sample = start + new Vector2(px + 2, py + 2);
                            var distance = adjacent.Min(rect => sample.DistanceTo(sample.Clamp(rect.Position, rect.End)));
                            var limit = 30 + 8 * Mathf.Sin(sample.X * .08f + sample.Y * .047f)
                                + 5 * Mathf.Sin(sample.Y * .14f);
                            if (distance > limit) continue;
                            var patch = new Rect2(start + new Vector2(px, py), new Vector2(4, 4));
                            Fill(forest, patch, new Color(.83f, .88f, .84f));
                        }
                    continue;
                }
                if (MarginOnly) continue;
                var material = type switch
                {
                    "water" => water,
                    "forest" => grass,
                    "wall" or "road" => stone,
                    "bridge" => bridge,
                    "village" or "c01.outpost" or "c01.field-post" => earth,
                    _ => grass
                };
                var height = Elevation[y * MapSize.X + x];
                var tint = height switch { 2 => new Color(1.02f, 1.04f, .99f), 3 => new Color(1.10f, 1.08f, .98f), _ => Colors.White };
                if (type == "water")
                {
                    // At a scenic perimeter, dissolve the water into the distant gorge instead
                    // of ending it in a bright rectangular game-board edge. Canonical tiles stay intact.
                    var open = new bool[] { Tile(x - 1, y) == "c01.outside", Tile(x + 1, y) == "c01.outside",
                        Tile(x, y - 1) == "c01.outside", Tile(x, y + 1) == "c01.outside" };
                    if (open.Any(value => value))
                    {
                        const int sampleStep = 2;
                        for (var py = 0; py < cell; py += sampleStep)
                            for (var px = 0; px < cell; px += sampleStep)
                            {
                                var distance = Math.Min(Math.Min(open[0] ? px + 1 : cell, open[1] ? cell - px - 1 : cell),
                                    Math.Min(open[2] ? py + 1 : cell, open[3] ? cell - py - 1 : cell));
                                var alpha = Mathf.SmoothStep(0, 22, distance);
                                Fill(water, new Rect2(start + new Vector2(px, py), Vector2.One * sampleStep),
                                    new Color(tint.R, tint.G, tint.B, alpha));
                            }
                    }
                    else Fill(water, area, tint);
                    for (var side = 0; side < 4; side++)
                    {
                        var neighbor = side switch { 0 => Tile(x-1,y), 1 => Tile(x+1,y), 2 => Tile(x,y-1), _ => Tile(x,y+1) };
                        if (neighbor is "water" or "bridge" or "c01.outside") continue;
                        for (var along = 0; along < cell; along += pixel)
                        {
                            var width = 2f + 1.3f * (1 + Mathf.Sin((x*cell+y*cell+along)*.17f));
                            var strip = side switch
                            {
                                0 => new Rect2(0,along,width,pixel), 1 => new Rect2(cell-width,along,width,pixel),
                                2 => new Rect2(along,0,pixel,width), _ => new Rect2(along,cell-width,pixel,width)
                            };
                            DrawRect(new Rect2(start+strip.Position,strip.Size),new Color("#3b726c"));
                        }
                    }
                    continue;
                }
                Fill(material, area, tint);
                if (type is "bridge" or "wall") continue;
                // Art contact is independent from terrain identity: forest canopies have
                // irregular soft-edged ground contacts and worn paving meets grass in drifts.
                if (type is "forest" or "road")
                {
                    var forestTile = type == "forest";
                    bool IsSeam(string neighbor) => forestTile
                        ? neighbor != "forest"
                        : neighbor is "plain" or "forest";
                    bool[] seam = [IsSeam(Tile(x-1,y)), IsSeam(Tile(x+1,y)),
                        IsSeam(Tile(x,y-1)), IsSeam(Tile(x,y+1))];
                    if (forestTile || seam.Any(value => value))
                    {
                        const int seamStep = 2;
                        for (var py = 0; py < cell; py += seamStep)
                            for (var px = 0; px < cell; px += seamStep)
                            {
                                var dist = Mathf.Min(Mathf.Min(seam[0] ? px + 1 : cell, seam[1] ? cell - px - 1 : cell),
                                    Mathf.Min(seam[2] ? py + 1 : cell, seam[3] ? cell - py - 1 : cell));
                                var phase = (x * cell + px) * .21f + (y * cell + py) * .12f;
                                var variation = 2.8f * Mathf.Sin(phase) + 1.4f * Mathf.Sin(phase * 2.3f);
                                var alpha = forestTile
                                    ? Mathf.SmoothStep(0, 12, dist + variation - 2)
                                    : 1 - Mathf.SmoothStep(0, 7, dist + variation);
                                if (alpha <= 0) continue;
                                Fill(forestTile ? forest : grass, new Rect2(start + new Vector2(px,py),
                                    Vector2.One * seamStep), new Color(tint.R,tint.G,tint.B,alpha));
                            }
                    }
                }
                // Dirt trails are authored center lines, sampled at this palette's integer grid.
                for (var py = 0; py < cell; py += 4)
                    for (var px = 0; px < cell; px += 4)
                    {
                        var at = start + new Vector2(px + 2, py + 2);
                        if (Art.Trails.Any(trail => OnTrail(trail, at)))
                            Fill(earth, new Rect2(start + new Vector2(px, py), new Vector2(4, 4)));
                    }
            }

    }

    private static bool OnTrail(PixelTrail trail, Vector2 point)
    {
        for (var i = 1; i < trail.Points.Length; i++)
        {
            var from = new Vector2(trail.Points[i - 1][0], trail.Points[i - 1][1]) * BoardProjection.TileSize;
            var to = new Vector2(trail.Points[i][0], trail.Points[i][1]) * BoardProjection.TileSize;
            if (Geometry2D.GetClosestPointToSegment(point, from, to).DistanceTo(point) <= trail.Width * .5f)
                return true;
        }
        return false;
    }
}
