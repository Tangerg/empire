#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Empire.Core.Geometry;
using Godot;

namespace Empire.Presentation;

public sealed record CartoonTrail(float Width, float[][] Points);
public sealed record CartoonClearing(float[] Center, float[] Radius);
public sealed record CartoonGroundPatch(float[] Center, float[] Radius, string Color);

public sealed class CartoonGroundDocument
{
    public string Grass { get; init; } = "";
    public string Earth { get; init; } = "";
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
            Position = projection.Project(Vector2.Zero), Scale = new Vector2(1, GroundVerticalScale),
            ZAsRelative = false, ZIndex = -4096
        };
        replacement.AddChild(backdrop);
        replacement.AddChild(ProjectedGround.Create(new(projection, field), logical, size,
            (new CartoonField { Tiles = tiles, MapSize = size, Art = _art, WaterMask = true },
                GD.Load<Shader>("res://assets/cartoon-c01/river_surface.gdshader"))));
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
            var contact = BoardLighting.PaintedSceneryContact(sprite, projection.LogicalCellContact(cell), _shadows);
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
    private GradientTexture2D? _patchGradient;
    private Texture2D? _water;
    private Texture2D? _earth;
    private Texture2D? _bridge;
    private Texture2D? _path;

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
        DrawTextureRect(_grass, Backdrop ? groundRect.Grow(_grass.GetWidth()) : groundRect, true, new Color(.96f, .98f, 1f));
        foreach (var patch in Art.Patches)
        {
            var color = new Color(patch.Color);
            // A single feathered value mass, shared texture and per-patch
            // tint. Avoid visible contour rings and a draw call per wedge.
            _patchGradient ??= new GradientTexture2D
            {
                Gradient = new Gradient
                {
                    Offsets = new[] { 0f, .40f, 1f },
                    Colors = new[] { Colors.White, new Color(1, 1, 1, .85f), new Color(1, 1, 1, 0) }
                },
                Width = 96, Height = 96,
                Fill = GradientTexture2D.FillEnum.Radial,
                FillFrom = new Vector2(.5f, .5f), FillTo = new Vector2(1, .5f)
            };
            var center = CellPoint(patch.Center);
            var radius = CellPoint(patch.Radius) * 1.14f;
            DrawTextureRect(_patchGradient, new Rect2(center - radius, radius * 2), false, new Color(color, .43f));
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
        var course = rows.Select(row => new Vector2(
            (row.Start + row.End) * cell / 2, (row.Y + .5f) * cell)).ToList();
        var centers = course.ToArray();
        for (var i = 1; i < course.Count - 1; i++)
            if (!rows[i].Bridge)
                course[i] = new Vector2((centers[i - 1].X + 2 * centers[i].X + centers[i + 1].X) / 4, centers[i].Y);
        course.Insert(0, new Vector2(course[0].X - cell, -cell * 2));
        course.Add(new Vector2(course[^1].X + cell * 2, (MapSize.Y + 2) * cell));
        var smooth = new List<Vector2> { course[0] };
        for (var i = 0; i < course.Count - 1; i++)
            for (var j = 1; j <= 8; j++)
            {
                var t = j / 8f;
                var before = course[Math.Max(0, i - 1)].X;
                var after = course[Math.Min(course.Count - 1, i + 2)].X;
                var x = Mathf.CubicInterpolate(course[i].X, course[i + 1].X, before, after, t);
                smooth.Add(new Vector2(x,
                    Mathf.Lerp(course[i].Y, course[i + 1].Y, t)));
            }
        var points = smooth.ToArray();
        var width = (rows[0].End - rows[0].Start) * cell;
        if (WaterMask)
        {
            // Same channel and crossing geometry as the static artwork. Soft inner bank
            // falloff keeps moving highlights off the dark contours and bridge decks.
            DrawColoredPolygon(RiverRibbon(points, width - 6), new Color(.25f, .25f, .25f));
            DrawColoredPolygon(RiverRibbon(points, width - 12), new Color(.65f, .65f, .65f));
            DrawColoredPolygon(RiverRibbon(points, width - 20), Colors.White);
            foreach (var row in rows.Where(row => row.Bridge))
                DrawRect(BridgeDeck(row.Start, row.End, row.Y).Grow(2), Colors.Black);
            return;
        }
        // The logical river owns the whole shore. Layer clay feet, shaded
        // exposed faces and mossy top lips as one continuous irregular bank
        // rather than scattering independent cliff stickers into the water.
        _earth ??= ResourceLoader.Load<Texture2D>(Art.Earth);
        DrawColoredPolygon(RiverRibbon(points, width + 32), new Color("#687e36"));
        DrawMaterial(RiverRibbon(points, width + 25), _earth);
        // The projected ground owns the detailed interior. The large backdrop
        // only shows the coarse continuation outside the registered board.
        if (!Backdrop)
            foreach (var side in new[] { -1, 1 })
                DrawBank(points, width, side);
        DrawColoredPolygon(RiverRibbon(points, width + 4), new Color("#225b5d"));
        _water ??= ResourceLoader.Load<Texture2D>(Art.Water);
        DrawColoredPolygon(RiverRibbon(points, width), new Color("#399fa1"));
        DrawMaterial(RiverRibbon(points, width - 6), _water);
        // Distinct pale foam arcs make the water read against its dark shoreline.
        for (var i = 4; i < points.Length - 4; i += 7 + i % 5)
        {
            if (Backdrop && points[i].Y >= 0 && points[i].Y <= MapSize.Y * cell)
                continue;
            var normal = (points[i + 1] - points[i - 1]).Normalized().Orthogonal();
            var tangent = (points[i + 1] - points[i - 1]).Normalized();
            foreach (var side in new[] { -1, 1 })
            {
                var at = RiverEdge(points[i], width - 8, side);
                var length = 5 + 4 * Mathf.Abs(Mathf.Sin(i * .85f + side));
                DrawPolyline(new[] { at - tangent * length, at - tangent * 2 - normal * side * 1.6f,
                    at + tangent * 2 - normal * side * 2.5f, at + tangent * length },
                    new Color("#b3e7d4"), 1.5f, true);
            }
        }
        if (!Backdrop)
            foreach (var row in rows.Where(row => row.Bridge))
                DrawBridge(BridgeDeck(row.Start, row.End, row.Y));
    }

    private void DrawBank(Vector2[] points, float width, int side)
    {
        // The two banks see the light differently, but the silhouette remains
        // registered to the canonical channel. Variable coarse strata and
        // rooted moss make the edge read as terrain, not a uniform outline.
        // Depth eases from the upper reach to the foreground. Vary the
        // exposed face width, not the navigable water/bridge silhouette.
        var topWidths = points.Select((p, i) => width + 23
            + (side > 0 ? 5 : 2) + 7 * Mathf.Clamp(p.Y / (MapSize.Y * BoardProjection.TileSize), 0, 1)
            + 4.5f * Mathf.Sin(i * .13f + side)).ToArray();
        var top = points.Select((p, i) => RiverEdge(p, topWidths[i], side)).ToArray();
        var foot = points.Select(p => RiverEdge(p, width + 6, side)).ToArray();
        var lip = points.Select((p, i) => RiverEdge(p, topWidths[i] - 4
            + 3.0f * Mathf.Sin(i * .39f + side) + 2f * Mathf.Sin(i * 1.31f), side)).ToArray();
        for (var i = 0; i + 1 < points.Length;)
        {
            var next = Math.Min(points.Length - 1, i + 2 + i % 4);
            var face = top.Skip(i).Take(next - i + 1)
                .Concat(foot.Skip(i).Take(next - i + 1).Reverse()).ToArray();
            var variation = .5f + .5f * Mathf.Sin(i * 1.73f + side * 1.8f);
            DrawMaterial(face, _earth!);
            DrawColoredPolygon(face, new Color(side < 0 ? "#4a352c" : "#74482c",
                .16f + .19f * variation));
            DrawLine(top[i], foot[i], new Color("#48382b", .83f), 1.5f, true);
            // Each plate has an uneven sunlit upper facet and one broad dark
            // lower face. The polygon follows the existing bank points.
            var middleA = top[i].Lerp(foot[i], .45f + variation * .16f);
            var middleB = top[next].Lerp(foot[next], .40f + variation * .20f);
            DrawColoredPolygon(new[] { top[i], top[next], middleB, middleA },
                new Color("#d69b58", side < 0 ? .11f : .22f));
            i = next;
        }
        for (var i = 0; i + 1 < points.Length; i++)
        {
            var outerA = RiverEdge(points[i], topWidths[i] + 8, side);
            var outerB = RiverEdge(points[i + 1], topWidths[i + 1] + 8, side);
            DrawColoredPolygon(new[] { outerA, outerB, lip[i + 1], lip[i] },
                new Color("#64823a"));
            DrawLine(lip[i], lip[i + 1], new Color("#3e542c", .9f), 1.7f, true);
        }
        // Small clusters of attached blades, all point toward the land. They
        // cannot advertise an additional cell or become a separate standing prop.
        for (var i = 3; i < points.Length - 3; i += 6 + i % 4)
        {
            var at = lip[i] + Vector2.Right * side * 2;
            var span = 3 + 2 * Mathf.Abs(Mathf.Sin(i * .71f));
            DrawColoredPolygon(new[] { at, at + new Vector2(side * 4, -span), at + new Vector2(side * 7, -1),
                at + new Vector2(side * 9, -span * .4f), at + new Vector2(side * 8, span * .65f) },
                new Color("#799c43"));
        }
    }

    private static Vector2[] RiverRibbon(Vector2[] points, float width)
    {
        // The channel is row-monotone; horizontal edge offsets cannot fold over on sharp bends.
        return points.Select(point => RiverEdge(point, width, -1))
            .Concat(points.Reverse().Select(point => RiverEdge(point, width, 1))).ToArray();
    }

    private static Vector2 RiverEdge(Vector2 point, float width, int side) => point + Vector2.Right * side *
        (width / 2 + 3.5f * Mathf.Sin(point.Y * .052f + side) + 2.4f * Mathf.Sin(point.Y * .17f + side));

    private static Rect2 BridgeDeck(int start, int end, int row)
    {
        const float cell = BoardProjection.TileSize;
        return new Rect2(start * cell - 9, row * cell - 7, (end - start) * cell + 18, cell + 14);
    }

    private void DrawBridge(Rect2 deck)
    {
        _bridge ??= ResourceLoader.Load<Texture2D>(Art.Bridge);
        DrawRect(new Rect2(deck.Position + new Vector2(2, 4), deck.Size - new Vector2(4, 3)),
            new Color(.13f, .24f, .19f, .35f));
        DrawTextureRect(_bridge, deck, false);
    }

    private void DrawTrails()
    {
        var paths = Art.Trails.Select(trail => (Curve: Smooth(trail.Points.Select(CellPoint).ToArray(), 12), trail.Width)).ToArray();
        var clearings = Art.Clearings.Select(clearing => OrganicEllipse(clearing.Center, clearing.Radius, 1)).ToArray();
        _path ??= ResourceLoader.Load<Texture2D>(Art.Path);
        // Paint all path borders first so intersections read as continuous earth, not overlapping strips.
        foreach (var (curve, width) in paths)
        {
            DrawColoredPolygon(Ribbon(curve, width + 4, 1.55f), new Color("#94a44e"));
            DrawPathCaps(curve, (width + 4) / 2, new Color("#94a44e"));
        }
        foreach (var clearing in Art.Clearings)
            DrawColoredPolygon(OrganicEllipse(clearing.Center, clearing.Radius, 1.07f), new Color("#94a44e"));
        foreach (var (curve, width) in paths)
        {
            DrawMaterial(Ribbon(curve, width, 1.55f), _path);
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
            var variation = Mathf.Sin(i * .46f) * 2.6f + Mathf.Sin(i * .19f + 1.3f) * 3.7f + Mathf.Sin(i * 1.41f) * 1.3f;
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
