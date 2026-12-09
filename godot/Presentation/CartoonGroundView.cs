#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Empire.Core.Geometry;
using Godot;

namespace Empire.Presentation;

public sealed record CartoonTrail(float Width, float[][] Points);
public sealed record CartoonClearing(float[] Center, float[] Radius);
public sealed record CartoonGroundPatch(float[] Center, float[] Radius, string? Color = null, bool Woodland = false);

public sealed class CartoonGroundDocument
{
    public string Grass { get; init; } = "";
    public string Earth { get; init; } = "";
    public string Woodland { get; init; } = "";
    public string Water { get; init; } = "";
    public string Bridge { get; init; } = "";
    public string Path { get; init; } = "";
    public CartoonGroundPatch[] Patches { get; init; } = Array.Empty<CartoonGroundPatch>();
    public CartoonClearing[] Clearings { get; init; } = Array.Empty<CartoonClearing>();
    public Dictionary<string, string> SiteArt { get; init; } = new(StringComparer.Ordinal);
    public CartoonTrail[] Trails { get; init; } = Array.Empty<CartoonTrail>();
}

/// <summary>Cartoon ground and site bodies project canonical terrain; the board still owns picking and orders.</summary>
public partial class CartoonGroundView : BoardGroundView
{
    private const float GroundVerticalScale = .72f;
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
            Transform = projection.FlatGroundTransform,
            ZAsRelative = false, ZIndex = -4096
        };
        replacement.AddChild(backdrop);
        var projected = ProjectedGround.Create(new(projection, field), logical, size,
            (new CartoonField { Tiles = tiles, MapSize = size, Art = _art, WaterMask = true },
                GD.Load<Shader>("res://assets/cartoon-c01/river_surface.gdshader")));
        projected.CoverFlatMargin(projection.FlatGroundTransform);
        replacement.AddChild(projected);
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
            var sprite = _environment.CreateSprite(prop, .85f);
            sprite.Position = projection.CellContact(cell);
            var contact = BoardLighting.CartoonSceneryContact(sprite, projection.LogicalCellContact(cell), _shadows, _art);
            contact.ZIndex = 1;
            logical.AddChild(contact);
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
    public bool WaterMask { get; init; }
    public CartoonGroundDocument Art { get; init; } = null!;
    private Texture2D? _grass;
    private Texture2D? _woodland;
    private Texture2D? _water;
    private Texture2D? _earth;
    private Texture2D? _bridge;
    private Texture2D? _path;
    private GradientTexture2D? _patch;
    private static readonly Color GrassTint = new(.96f, .98f, 1f);

    public override void _Draw()
    {
        if (WaterMask)
        {
            DrawRiver();
            return;
        }
        const float cell = BoardProjection.TileSize;
        var size = (Vector2)MapSize * cell;
        _grass ??= ResourceLoader.Load<Texture2D>(Art.Grass);
        TextureRepeat = TextureRepeatEnum.Enabled;
        var groundRect = new Rect2(Vector2.Zero, size);
        DrawTextureRect(_grass, Backdrop ? groundRect.Grow(_grass.GetWidth()) : groundRect, true, GrassTint);
        _patch ??= new GradientTexture2D
        {
            Width = 128, Height = 128, Fill = GradientTexture2D.FillEnum.Radial,
            FillFrom = new(.5f, .5f), FillTo = new(1f, .5f),
            Gradient = new Gradient { Offsets = new[] { 0f, .45f, 1f }, Colors = new[] { Colors.White, new Color(1, 1, 1, .8f), new Color(1, 1, 1, 0) } }
        };
        var groves = Art.Patches.Where(patch => patch.Woodland)
            .Select(patch => OrganicEllipse(patch.Center, patch.Radius, 1, roughness: .95f)).ToArray();
        if (groves.Length > 0)
        {
            _woodland ??= ResourceLoader.Load<Texture2D>(Art.Woodland);
            DrawBlendedSurface(groves, _woodland, new Color(1.07f, 1.10f, 1.05f));
        }
        foreach (var patch in Art.Patches.Where(patch => !patch.Woodland))
        {
            var radius = CellPoint(patch.Radius);
            DrawTextureRect(_patch, new Rect2(CellPoint(patch.Center) - radius, radius * 2), false, new Color(new Color(patch.Color ?? throw new InvalidOperationException("Meadow patch requires a color.")), .44f));
        }
        if (!Backdrop)
            DrawTrails();
        DrawRiver();
    }

    private void DrawRiver()
    {
        const float cell = BoardProjection.TileSize;
        var rows = new List<(int Y, int Start, int End, bool Bridge)>();
        for (var y = 0; y < MapSize.Y; y++)
        {
            var channel = Enumerable.Range(0, MapSize.X)
                .Where(x => Tiles[y * MapSize.X + x] is "water" or "bridge").ToArray();
            if (channel.Length == 0)
                continue;
            rows.Add((y, channel[0], channel[^1] + 1,
                channel.All(x => Tiles[y * MapSize.X + x] == "bridge")));
        }
        if (rows.Count == 0)
            return;
        var course = rows.Select(row => new RiverSample(
            new Vector2((row.Start + row.End) * cell / 2, (row.Y + .5f) * cell),
            (row.End - row.Start) * cell / 2)).ToList();
        var centers = course.ToArray();
        for (var i = 1; i < course.Count - 1; i++)
            if (!rows[i].Bridge)
                course[i] = course[i] with { Center = new Vector2(
                    (centers[i - 1].Center.X + 2 * centers[i].Center.X + centers[i + 1].Center.X) / 4,
                    centers[i].Center.Y) };
        // The upstream and downstream pools occupy only scenic margin beyond
        // the canonical board. On playable rows, close to a crossing, the
        // width and center retain the registered two-tile bridge geometry.
        var first = course[0];
        var last = course[^1];
        course.Insert(0, new RiverSample(new(first.Center.X - 26, -cell * 2), first.HalfWidth + 72));
        course.Insert(1, new RiverSample(new(first.Center.X - 13, first.Center.Y - 2 * cell), first.HalfWidth + 42));
        course.Add(new RiverSample(new(last.Center.X + 28, last.Center.Y + 2 * cell), last.HalfWidth + 40));
        course.Add(new RiverSample(new(last.Center.X + 80, (MapSize.Y + 2) * cell), last.HalfWidth + 72));
        var bridges = rows.Where(row => row.Bridge).Select(row => (row.Y + .5f) * cell).ToArray();
        var points = new List<RiverSample> { course[0] };
        for (var i = 0; i < course.Count - 1; i++)
            for (var j = 1; j <= 8; j++)
            {
                var t = j / 8f;
                var before = course[Math.Max(0, i - 1)].Center.X;
                var after = course[Math.Min(course.Count - 1, i + 2)].Center.X;
                var x = Mathf.CubicInterpolate(course[i].Center.X, course[i + 1].Center.X, before, after, t);
                var y = Mathf.Lerp(course[i].Center.Y, course[i + 1].Center.Y, t);
                var distance = bridges.Select(bridge => Mathf.Abs(y - bridge)).DefaultIfEmpty(cell).Min();
                var variation = Mathf.Clamp(distance / (cell * .8f), 0, 1);
                var half = Mathf.Lerp(course[i].HalfWidth, course[i + 1].HalfWidth, t);
                var bend = variation * (4.6f * Mathf.Sin(y * .029f) + 2.5f * Mathf.Sin(y * .073f + 1));
                points.Add(new RiverSample(new(x, y), half + bend, variation));
            }
        var river = points.ToArray();
        if (WaterMask)
        {
            // Same channel and crossing geometry as the static artwork. Soft inner bank
            // falloff keeps moving highlights off the dark contours and bridge decks.
            DrawColoredPolygon(RiverRibbon(river, -3), new Color(.25f, .25f, .25f));
            DrawColoredPolygon(RiverRibbon(river, -6), new Color(.65f, .65f, .65f));
            DrawColoredPolygon(RiverRibbon(river, -10), Colors.White);
            foreach (var row in rows.Where(row => row.Bridge))
                DrawRect(BridgeDeck(row.Start, row.End, row.Y).Grow(2), Colors.Black);
            return;
        }
        // The continuous channel is a flat painted water surface, as in the
        // actual reference game. Organic dry soil is one layer; a narrow
        // darker water lip separates it without turning it into a raised cliff.
        _earth ??= ResourceLoader.Load<Texture2D>(Art.Earth);
        var shore = RiverRibbon(river, 13, organicShore: true);
        DrawBlendedSurface(new[] { shore }, _earth);
        // Landing aprons connect the dry paths to the bridge deck. Water is
        // drawn afterwards, so these do not invent additional traversable land.
        if (!Backdrop)
            foreach (var row in rows.Where(row => row.Bridge))
            {
                var deck = BridgeDeck(row.Start, row.End, row.Y);
                var y = deck.GetCenter().Y;
                var landings = new[] { deck.Position.X + 3, deck.End.X - 3 }
                    .Select(x => Splatter(new Vector2(x, y), Vector2.Right, 17, 13, false)).ToArray();
                DrawBlendedSurface(landings, _path ??= ResourceLoader.Load<Texture2D>(Art.Path));
            }
        // Sky reflection fills the channel; a low-contrast shallows band
        // blends into the wet earth instead of a black artificial outline.
        DrawColoredPolygon(RiverRibbon(river, 2), new Color("#777b64"));
        DrawColoredPolygon(RiverRibbon(river, -.5f), new Color("#7ba89f"));
        _water ??= ResourceLoader.Load<Texture2D>(Art.Water);
        DrawMaterial(RiverRibbon(river, -4), _water);
        if (!Backdrop)
            foreach (var row in rows.Where(row => row.Bridge))
                DrawBridge(BridgeDeck(row.Start, row.End, row.Y));
    }

    private readonly record struct RiverSample(Vector2 Center, float HalfWidth, float Variation = 1);

    private static Vector2[] RiverRibbon(RiverSample[] points, float offset, bool organicShore = false)
    {
        // Row-monotone banks remain a simple polygon. Width variation is
        // shared by all material layers and the animated-water mask.
        return points.Select(point => RiverEdge(point, offset, -1, organicShore))
            .Concat(points.Reverse().Select(point => RiverEdge(point, offset, 1, organicShore))).ToArray();
    }

    private static Vector2 RiverEdge(RiverSample point, float offset, int side, bool organicShore)
    {
        var y = point.Center.Y;
        var shape = point.Variation * (5.5f * Mathf.Sin(y * .035f + side * 2.1f)
            + 2.2f * Mathf.Sin(y * .095f + side));
        var shore = organicShore ? 5f * Mathf.Sin(y * .025f + side * 2)
            + 3f * Mathf.Sin(y * .083f + side) : 0;
        return point.Center + Vector2.Right * side * (point.HalfWidth + offset + shape + shore);
    }

    private static Rect2 BridgeDeck(int start, int end, int row)
    {
        const float cell = BoardProjection.TileSize;
        return new Rect2(start * cell - 9, row * cell - 7, (end - start) * cell + 18, cell + 14);
    }

    private void DrawBridge(Rect2 deck)
    {
        _bridge ??= ResourceLoader.Load<Texture2D>(Art.Bridge);
        // A soft narrow bearing shadow below the deck, not a floating rectangle.
        var shadow = new Rect2(deck.Position + new Vector2(1, deck.Size.Y * .62f),
            new Vector2(deck.Size.X - 2, deck.Size.Y * .72f));
        DrawTextureRect(_patch!, shadow, false, new Color(.18f, .27f, .25f, .60f));
        DrawTextureRect(_bridge, deck, false);
    }

    private void DrawTrails()
    {
        var paths = Art.Trails.SelectMany(trail => TrailOutline(
            Smooth(trail.Points.Select(CellPoint).ToArray(), 12), trail.Width));
        var clearings = Art.Clearings.Select(clearing => OrganicEllipse(clearing.Center, clearing.Radius, 1));
        _path ??= ResourceLoader.Load<Texture2D>(Art.Path);
        DrawBlendedSurface(paths.Concat(clearings).ToArray(), _path);
    }

    // A material's edge is a narrow painted transition, not a series of
    // alternating opaque islands. Register the feather and the interior to
    // the same world UVs so paths remain continuous at junctions.
    private void DrawBlendedSurface(Vector2[][] surfaces, Texture2D material, Color? tint = null)
    {
        var color = tint ?? (material == _path ? new Color(.96f, .98f, 1f) : Colors.White);
        var vertices = new List<Vector2>();
        var colors = new List<Color>();
        var indices = new List<int>();
        var paintedSurfaces = new List<Vector2[]>();
        foreach (var polygon in surfaces)
        {
            // Densify long edges to vary the brush transition without
            // introducing repeated jagged opaque grass splats.
            var outline = new List<Vector2>();
            for (var i = 0; i < polygon.Length; i++)
            {
                var a = polygon[i];
                var b = polygon[(i + 1) % polygon.Length];
                var steps = Math.Max(1, Mathf.CeilToInt(a.DistanceTo(b) / 7f));
                for (var j = 0; j < steps; j++)
                    outline.Add(a.Lerp(b, (float)j / steps));
            }
            var area = 0f;
            for (var i = 0; i < outline.Count; i++)
                area += outline[i].Cross(outline[(i + 1) % outline.Count]);
            var sign = Mathf.Sign(area);
            // Preserve the large-scale silhouette but give the brush edge
            // small coherent lobes. Limit displacement by the local segment
            // lengths so narrow corners cannot cross themselves.
            var brushed = new Vector2[outline.Count];
            for (var i = 0; i < outline.Count; i++)
            {
                var point = outline[i];
                var left = point - outline[(i + outline.Count - 1) % outline.Count];
                var right = outline[(i + 1) % outline.Count] - point;
                var outward = new Vector2(left.Normalized().Y + right.Normalized().Y,
                    -left.Normalized().X - right.Normalized().X).Normalized() * sign;
                var room = Mathf.Min(3.5f, Mathf.Min(left.Length(), right.Length()) * .32f);
                var brush = (Noise(point, .22f) - .35f) * room;
                brushed[i] = point + outward * brush;
            }
            paintedSurfaces.Add(brushed);
            var first = vertices.Count;
            for (var i = 0; i < brushed.Length; i++)
            {
                var point = brushed[i];
                var before = (point - brushed[(i + brushed.Length - 1) % brushed.Length]).Normalized();
                var after = (brushed[(i + 1) % brushed.Length] - point).Normalized();
                var outward = new Vector2(before.Y + after.Y, -before.X - after.X).Normalized() * sign;
                // Short soft brush falloff rather than a blurred border.
                var feather = 1.5f + 3.5f * Noise(point, .17f);
                vertices.Add(point);
                vertices.Add(point + outward * feather);
                colors.Add(color);
                colors.Add(new Color(color, 0));
                var a = first + i * 2;
                var b = first + ((i + 1) % brushed.Length) * 2;
                indices.AddRange([a, b, a + 1, a + 1, b, b + 1]);
            }
        }
        if (indices.Count > 0)
            RenderingServer.CanvasItemAddTriangleArray(GetCanvasItem(), indices.ToArray(),
                vertices.ToArray(), colors.ToArray(), vertices.Select(point => point / material.GetSize()).ToArray(),
                [], [], material.GetRid());
        DrawMaterialBatch(paintedSurfaces, material, color);
    }

    // Static materials share the same sampled texture and can be submitted in
    // one draw, including on the continuously rendered off-board backdrop.
    private void DrawMaterialBatch(IEnumerable<Vector2[]> polygons, Texture2D texture, Color? tint = null)
    {
        var vertices = new List<Vector2>();
        var indices = new List<int>();
        foreach (var polygon in polygons)
        {
            var triangles = Geometry2D.TriangulatePolygon(polygon);
            if (triangles.Length == 0)
                throw new InvalidOperationException("Invalid cartoon material polygon.");
            indices.AddRange(triangles.Select(index => index + vertices.Count));
            vertices.AddRange(polygon);
        }
        if (indices.Count == 0)
            return;
        RenderingServer.CanvasItemAddTriangleArray(GetCanvasItem(), indices.ToArray(), vertices.ToArray(),
            [tint ?? Colors.White], vertices.Select(point => point / texture.GetSize()).ToArray(),
            [], [], texture.GetRid());
    }

    private static float Noise(Vector2 point, float frequency) =>
        .5f + .5f * Mathf.Sin(point.X * frequency + point.Y * (frequency * 1.37f) + Mathf.Sin(point.X * .071f - point.Y * .091f));

    internal static Vector2[] Splatter(Vector2 centre, Vector2 tangent, float span, float depth, bool grass)
    {
        var normal = tangent.Orthogonal();
        var count = grass ? 12 : 18;
        return Enumerable.Range(0, count).Select(i =>
        {
            var angle = i * Mathf.Tau / count;
            var variation = grass ? (i % 2 == 0 ? 1f : .60f) : .86f + .14f * Mathf.Sin(i * 2.31f);
            return centre + (tangent * (Mathf.Cos(angle) * span)
                + normal * (Mathf.Sin(angle) * depth)) * variation;
        }).ToArray();
    }

    private static Vector2 CellPoint(float[] point) => new Vector2(point[0], point[1]) * BoardProjection.TileSize;

    private void DrawMaterial(Vector2[] points, Texture2D texture, Color? tint = null) =>
        DrawPolygon(points, new[] { tint ?? Colors.White }, points.Select(point => point / texture.GetSize()).ToArray(), texture);

    private static Vector2[] OrganicEllipse(float[] centerCells, float[] radiusCells, float scale, float roughness = 1)
    {
        var center = CellPoint(centerCells);
        var radius = CellPoint(radiusCells) * scale;
        return Enumerable.Range(0, 40).Select(i =>
        {
            var angle = i * Mathf.Tau / 40;
            var irregular = 1 + roughness * (.10f * Mathf.Sin(angle * 7 + 1) + .05f * Mathf.Cos(angle * 11));
            return center + new Vector2(Mathf.Cos(angle) * radius.X, Mathf.Sin(angle) * radius.Y) * irregular;
        }).ToArray();
    }

    // Godot computes the union of the offset stroke, including curved joins.
    // Hand-offset normals intersect at tight bends and cannot be triangulated.
    private static Godot.Collections.Array<Vector2[]> TrailOutline(Vector2[] points, float width) =>
        Geometry2D.OffsetPolyline(points, width / 2, Geometry2D.PolyJoinType.Round, Geometry2D.PolyEndType.Round);

    private static Vector2[] Smooth(Vector2[] points, int steps)
    {
        var result = new List<Vector2> { points[0] };
        for (var i = 0; i < points.Length - 1; i++)
            for (var j = 1; j <= steps; j++)
                result.Add(points[i].CubicInterpolate(points[i+1], points[Math.Max(0, i-1)], points[Math.Min(points.Length-1, i+2)], (float)j / steps));
        return result.ToArray();
    }
}
