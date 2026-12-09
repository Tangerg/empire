#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Empire.Core.Geometry;
using Godot;

namespace Empire.Presentation;

public sealed record CartoonTrail(float Width, float[][] Points);
public sealed record CartoonClearing(float[] Center, float[] Radius);
public sealed record CartoonGroundPatch(float[] Center, float[] Radius, string Texture, float Opacity = 1, bool OverTrail = false);
public sealed record PaintedCourtRoom(string Floor, int[] Origin, int[] Size, float[]? Tint = null)
{
    public Rect2I Area => new(new Vector2I(Origin[0], Origin[1]), new Vector2I(Size[0], Size[1]));
}
public sealed record PaintedCourtWall(string Art, int[][] Cells, bool Flip = false);
public sealed record PaintedCourt(PaintedCourtRoom[] Rooms, PaintedCourtWall[] Walls, string Edge, string EdgePlants);
public sealed record PaintedBridgeRail(string Texture, float[] Start, float[] End, float SourcePostHeight, float LogicalPostHeight);

public sealed class CartoonGroundDocument
{
    public string Grass { get; init; } = "";
    public string Water { get; init; } = "";
    public string Bridge { get; init; } = "";
    public string Path { get; init; } = "";
    public float? GrassPeriod { get; init; }
    public float? PathPeriod { get; init; }
    public float? WaterPeriod { get; init; }
    public CartoonGroundPatch[] Patches { get; init; } = Array.Empty<CartoonGroundPatch>();
    public CartoonClearing[] Clearings { get; init; } = Array.Empty<CartoonClearing>();
    public Dictionary<string, string> SiteArt { get; init; } = new(StringComparer.Ordinal);
    public string[] ForestArt { get; init; } = Array.Empty<string>();
    public string? ForestFloor { get; init; }
    public string? RiverBankFloor { get; init; }
    public string? RiverBankPlants { get; init; }
    public PaintedBridgeRail? BridgeRail { get; init; }
    public CartoonTrail[] Trails { get; init; } = Array.Empty<CartoonTrail>();
    public PaintedCourt? Court { get; init; }
}

/// <summary>Cartoon ground and site bodies project canonical terrain; the board still owns picking and orders.</summary>
public partial class CartoonGroundView : BoardGroundView
{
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

    private static Vector2[] SiteFootprint(Sprite2D sprite)
    {
        // In dimetric view the roof can project across other legal cells.
        // It still occludes the world visually; only the lower foundation
        // accepts site clicks, so the terrain behind remains operable.
        var rect = sprite.GetRect();
        var top = rect.Position.Y + rect.Size.Y * .64f;
        return [new(rect.Position.X, top), new(rect.End.X, top),
            rect.End, new(rect.Position.X, rect.End.Y)];
    }

    private static void AddBridgeFaces(Node2D parent, BoardProjection projection, string[] tiles, Vector2I size)
    {
        // The deck remains a planar ground material. The visible timber side
        // faces are upright screen-space geometry, never baked into or
        // foreshortened a second time with the deck texture.
        foreach (var row in CartoonField.RiverRows(tiles, size).Where(row => row.Bridge))
        {
            var deck = CartoonField.BridgeDeck(row.Start, row.End, row.Y);
            var topRight = projection.Project(new Vector2(deck.End.X, deck.Position.Y));
            var bottomRight = projection.Project(deck.End);
            var bottomLeft = projection.Project(new Vector2(deck.Position.X, deck.End.Y));
            var thickness = 3f;
            var depth = projection.LayerAtDepth(projection.Depth(deck.End) + thickness, BoardDepthLayer.Surface);
            void Face(Vector2 a, Vector2 b, Color color)
            {
                var side = new Polygon2D
                {
                    Name = "BridgeTimberFace",
                    Polygon = [a, b, b + Vector2.Down * thickness, a + Vector2.Down * thickness],
                    VertexColors = [color.Lightened(.12f), color.Lightened(.12f), color.Darkened(.20f), color.Darkened(.20f)],
                    ZAsRelative = false, ZIndex = depth
                };
                parent.AddChild(side);
            }
            Face(topRight, bottomRight, new Color("#5b4631"));
            Face(bottomRight, bottomLeft, new Color("#7c5a39"));
        }
    }

    private void AddBridgeRails(Node2D parent, BoardProjection projection, string[] tiles, Vector2I size, PaintedBridgeRail rail)
    {
        var texture = ResourceLoader.Load<Texture2D>(rail.Texture)
            ?? throw new InvalidOperationException($"Missing painted bridge railing: {rail.Texture}.");
        if (rail.Start.Length != 2 || rail.End.Length != 2 || rail.SourcePostHeight <= 0 || rail.LogicalPostHeight <= 0)
            throw new InvalidOperationException("Invalid painted bridge rail registration.");
        var sourceStart = new Vector2(rail.Start[0], rail.Start[1]);
        var sourceEnd = new Vector2(rail.End[0], rail.End[1]);
        var sourceAxis = sourceEnd - sourceStart;
        if (!sourceStart.IsFinite() || !sourceEnd.IsFinite() || sourceAxis.X <= 0
            || sourceStart.X < 0 || sourceEnd.X > texture.GetWidth())
            throw new InvalidOperationException("Invalid painted bridge rail endpoints.");
        foreach (var row in CartoonField.RiverRows(tiles, size).Where(row => row.Bridge))
        {
            var deck = CartoonField.BridgeDeck(row.Start, row.End, row.Y);
            foreach (var y in new[] { deck.Position.Y + 3, deck.End.Y - 3 })
            {
                var logicalStart = new Vector2(deck.Position.X + 3, y);
                var logicalEnd = new Vector2(deck.End.X - 3, y);
                var a = projection.Project(logicalStart);
                var b = projection.Project(logicalEnd);
                var axis = b - a;
                var basisY = new Vector2(0, rail.LogicalPostHeight / rail.SourcePostHeight);
                var basisX = (axis - basisY * sourceAxis.Y) / sourceAxis.X;
                var origin = a - basisX * sourceStart.X - basisY * sourceStart.Y;
                var transform = new Transform2D(basisX, basisY, origin);
                // Split the continuous bitmap at its span midpoints so a unit
                // walking on the bridge is occluded by the correct near rail,
                // without creating a second collision or picking surface.
                const int segments = 3;
                for (var i = 0; i < segments; i++)
                {
                    var left = i == 0 ? 0 : Mathf.RoundToInt(sourceStart.X + sourceAxis.X * i / segments);
                    var right = i == segments - 1 ? texture.GetWidth() : Mathf.RoundToInt(sourceStart.X + sourceAxis.X * (i + 1) / segments);
                    var image = new Sprite2D
                    {
                        Name = $"BridgeRail_{row.Y}_{y}_{i}", Texture = texture,
                        Centered = false, Offset = new Vector2(left, 0),
                        RegionEnabled = true, RegionRect = new Rect2(left, 0, right - left, texture.GetHeight()),
                        RegionFilterClipEnabled = true, Transform = transform
                    };
                    parent.AddChild(image);
                    var contact = logicalStart.Lerp(logicalEnd, (i + .5f) / segments);
                    _depth.Add(new(image, contact, 1, new SpriteStandingVisual(image, receivesPointer: false, registeredFrontOffset: Vector2.Zero)));
                }
            }
        }
    }

    private void AddCourtWalls(Node2D parent, Node2D ground, BoardProjection projection, string[] tiles, Vector2I size, PaintedCourt court)
    {
        var areas = court.Rooms.Select(room => room.Area).ToArray();
        var expected = Enumerable.Range(0, tiles.Length)
            .Where(index => tiles[index] == "wall" && areas.Any(area => area.HasPoint(new(index % size.X, index / size.X))))
            .Select(index => new Coord(index % size.X, index / size.X)).ToHashSet();
        var claimed = new HashSet<Coord>();
        // Each hand-painted continuous strip is an authored visual grouping
        // of canonical blocked cells, never a second source of traversal.
        foreach (var wall in court.Walls)
        {
            var cells = wall.Cells.Select(cell => new Coord(cell[0], cell[1])).ToArray();
            if (cells.Length == 0 || cells.Any(cell => !expected.Contains(cell) || !claimed.Add(cell)))
                throw new InvalidOperationException("Painted wall does not uniquely cover canonical court wall cells.");
            var contact = cells.Select(projection.LogicalCellContact).Aggregate(Vector2.Zero, (sum, point) => sum + point) / cells.Length;
            var sprite = _environment.CreateSprite(wall.Art, flip: wall.Flip);
            sprite.Name = $"PaintedCourtWall_{cells[0].X}_{cells[0].Y}";
            sprite.Position = projection.Project(contact);
            parent.AddChild(sprite);
            var shadow = BoardLighting.CartoonSceneryContact(sprite, contact, _shadows);
            shadow.ZIndex = 1;
            ground.AddChild(shadow);
            if (wall.Art is "cartoon-hamlet-shop" or "cartoon-hamlet-inn")
                sprite.AddChild(BoardLighting.CreateCourtGlow(sprite, new Color(1f, .67f, .31f, .14f), new(.56f, .47f), new(98, 90)));
            _depth.Add(new(sprite, contact, 1, new SpriteStandingVisual(sprite, receivesPointer: false)));
        }
        if (!claimed.SetEquals(expected))
            throw new InvalidOperationException("Painted court wall coverage differs from the canonical layout.");
    }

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
        var cliff = ResourceLoader.Load<Texture2D>(_art.Path);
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
        AddBridgeFaces(replacement, projection, tiles, size);
        if (_authoredGround is not null)
        {
            _authoredGround.GetParent().RemoveChild(_authoredGround);
            logical.AddChild(_authoredGround);
        }
        _depth.Clear();
        _sites.Clear();
        if (_art.BridgeRail is { } bridgeRail)
            AddBridgeRails(replacement, projection, tiles, size, bridgeRail);
        if (_art.Court is { } court)
        {
            AddCourtWalls(replacement, logical, projection, tiles, size, court);
        }

        for (var index = 0; index < tiles.Length; index++)
        {
            var cell = new Coord(index % size.X, index / size.X);
            var forest = tiles[index] == "forest" && _art.ForestArt.Length > 0;
            if (!forest && !_art.SiteArt.TryGetValue(tiles[index], out _))
                continue;
            // Forest art is derived from canonical forest terrain, rather than
            // maintaining a second independent set of woods in scene placements.
            var variant = (cell.X * 13 + cell.Y * 7) % 11;
            var prop = forest ? _art.ForestArt[variant % _art.ForestArt.Length] : _art.SiteArt[tiles[index]];
            var sprite = _environment.CreateSprite(prop, forest ? .77f + variant % 4 * .09f : .95f, flip: forest && variant % 2 == 0);
            sprite.Position = projection.CellContact(cell);
            var contact = BoardLighting.CartoonSceneryContact(sprite, projection.LogicalCellContact(cell), _shadows);
            contact.ZIndex = 1;
            logical.AddChild(contact);
            replacement.AddChild(sprite);
            _depth.Add(new(sprite, projection.LogicalCellContact(cell), 1,
                forest ? new SpriteStandingVisual(sprite, receivesPointer: false) : new SpriteStandingVisual(sprite, localPointer: SiteFootprint(sprite)), forest ? null : cell));
            if (!forest)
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
    private Texture2D? _water;
    private Texture2D? _bridge;
    private Texture2D? _path;
    private GradientTexture2D? _bridgeShadow;
    private readonly Dictionary<string, Texture2D> _surfaceTextures = new(StringComparer.Ordinal);
    private static readonly Color GrassTint = Colors.White;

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
        var margin = Vector2.One * BoardProjection.TileSize * 36;
        if (Backdrop)
            groundRect = new Rect2(groundRect.Position - margin, groundRect.Size + margin * 2);
        // Register the brushwork to world coordinates in both the board and
        // its scenic continuation; source resolution is not world scale.
        DrawMaterial([groundRect.Position, new(groundRect.End.X, groundRect.Position.Y),
            groundRect.End, new(groundRect.Position.X, groundRect.End.Y)],
            _grass!, GrassTint, Art.GrassPeriod);
        _bridgeShadow ??= new GradientTexture2D
        {
            Width = 128, Height = 128, Fill = GradientTexture2D.FillEnum.Radial,
            FillFrom = new(.5f, .5f), FillTo = new(1f, .5f),
            Gradient = new Gradient { Offsets = new[] { 0f, .45f, 1f }, Colors = new[] { Colors.White, new Color(1, 1, 1, .8f), new Color(1, 1, 1, 0) } }
        };
        DrawPatches(overTrail: false);
        if (!Backdrop && Art.ForestFloor is { } forestFloor)
        {
            var texture = SurfaceTexture(forestFloor);
            for (var index = 0; index < Tiles.Length; index++)
            {
                if (Tiles[index] != "forest")
                    continue;
                var center = new Vector2(index % MapSize.X + .5f, index / MapSize.X + .5f) * cell;
                var span = Vector2.One * cell * 1.65f;
                DrawTextureRect(texture, new Rect2(center - span / 2, span), false, new Color(1, 1, 1, .76f));
            }
        }
        if (!Backdrop)
            DrawTrails();
        DrawPatches(overTrail: true);
        if (Art.Court is { } court)
            DrawCourtFloor(court);
        DrawRiver();
    }

    private Texture2D SurfaceTexture(string path)
    {
        // Custom draw commands retain RIDs, not managed resource references.
        // The field owns those textures for the lifetime of its draw commands.
        if (!_surfaceTextures.TryGetValue(path, out var texture))
        {
            texture = ResourceLoader.Load<Texture2D>(path)
                ?? throw new InvalidOperationException($"Missing painted ground material: {path}.");
            _surfaceTextures.Add(path, texture);
        }
        return texture;
    }

    private void DrawCourtFloor(PaintedCourt court)
    {
        var rooms = court.Rooms.Select(room => (room.Floor, room.Tint, Rect: new Rect2(
            (Vector2)room.Area.Position * BoardProjection.TileSize,
            (Vector2)room.Area.Size * BoardProjection.TileSize))).ToArray();
        // Outdoor flagstones sit in the soil, not on a raised game board.
        // A continuous weathered apron is generated from the same room geometry.
        _path ??= ResourceLoader.Load<Texture2D>(Art.Path);
        var aprons = rooms.Select(room =>
        {
            var r = room.Rect.Grow(7);
            return new[] { r.Position, new Vector2(r.End.X, r.Position.Y),
                r.End, new Vector2(r.Position.X, r.End.Y) };
        }).ToArray();
        DrawFeatheredSurface(aprons, _path!);
        var period = 3.6f * BoardProjection.TileSize;
        foreach (var (floor, tint, rect) in rooms)
        {
            var points = new[] { rect.Position, new Vector2(rect.End.X, rect.Position.Y),
                rect.End, new Vector2(rect.Position.X, rect.End.Y) };
            var color = tint is null ? Colors.White : new Color(tint[0], tint[1], tint[2]);
            DrawPolygon(points, new[] { color }, points.Select(point => point / period).ToArray(), SurfaceTexture(floor));
        }
        if (Backdrop)
            return;
        var edge = SurfaceTexture(court.Edge);
        var plants = SurfaceTexture(court.EdgePlants);
        var cells = court.Rooms.SelectMany(room => Enumerable.Range(room.Area.Position.Y, room.Area.Size.Y)
            .SelectMany(y => Enumerable.Range(room.Area.Position.X, room.Area.Size.X)
                .Select(x => new Vector2I(x, y)))).ToHashSet();
        // Hand-painted crumbled flagstone and small grasses break the exposed
        // perimeter; internal room seams stay flush and traversability is unchanged.
        foreach (var cell in cells.OrderBy(c => c.Y).ThenBy(c => c.X))
            foreach (var direction in new[] { Vector2I.Left, Vector2I.Right, Vector2I.Up, Vector2I.Down })
            {
                if (cells.Contains(cell + direction))
                    continue;
                var variant = (cell.X * 17 + cell.Y * 11 + direction.X * 3 + direction.Y * 7) & 7;
                if (variant == 0 || variant == 5)
                    continue;
                var center = ((Vector2)cell + new Vector2(.5f, .5f)
                    + (Vector2)direction * .58f) * BoardProjection.TileSize;
                var span = new Vector2(25 + variant * 2, 23 + variant);
                var material = variant % 3 == 1 ? plants : edge;
                DrawTextureRect(material, new Rect2(center - span / 2, span), false,
                    new Color(1, 1, 1, variant % 3 == 1 ? .85f : .82f));
            }
    }

    private void DrawPatches(bool overTrail)
    {
        // Edge accents may overlap paths; their material and registration
        // remain independent of traversal and the path's continuous interior.
        foreach (var patch in Art.Patches.Where(patch => patch.OverTrail == overTrail))
        {
            var radius = CellPoint(patch.Radius);
            if (!radius.IsFinite() || radius.X <= 0 || radius.Y <= 0
                || !float.IsFinite(patch.Opacity) || patch.Opacity < 0 || patch.Opacity > 1)
                throw new InvalidOperationException("Invalid cartoon ground patch geometry or opacity.");
            var texture = SurfaceTexture(patch.Texture);
            DrawTextureRect(texture, new Rect2(CellPoint(patch.Center) - radius, radius * 2),
                false, new Color(1, 1, 1, patch.Opacity));
        }
    }

    private void DrawRiver()
    {
        const float cell = BoardProjection.TileSize;
        var rows = RiverRows(Tiles, MapSize);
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
        course.Insert(0, new RiverSample(new(first.Center.X - 130, -cell * 24), first.HalfWidth + 72));
        course.Insert(1, new RiverSample(new(first.Center.X - 13, first.Center.Y - 2 * cell), first.HalfWidth + 42));
        course.Add(new RiverSample(new(last.Center.X + 28, last.Center.Y + 2 * cell), last.HalfWidth + 40));
        course.Add(new RiverSample(new(last.Center.X + 190, (MapSize.Y + 24) * cell), last.HalfWidth + 72));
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
                var bend = variation * (5.6f * Mathf.Sin(y * .029f) + 2.5f * Mathf.Sin(y * .073f + 1));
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
        var shore = RiverRibbon(river, 13, organicShore: true);
        DrawFeatheredSurface(new[] { shore }, _grass!, new Color(.83f, .85f, .79f));
        // Broad irregular painted soil patches meet the wet lip, rather than
        // a uniform artificial embankment stripe. The water layer clips the
        // inward half of each stamp; canonical traversal is untouched.
        if (!Backdrop && Art.RiverBankFloor is { } bankFloor)
        {
            var texture = SurfaceTexture(bankFloor);
            var plants = Art.RiverBankPlants is { } bankPlants ? SurfaceTexture(bankPlants) : texture;
            for (var i = 2; i < course.Count - 2; i++)
            {
                var sample = course[i];
                if (bridges.Any(bridge => Mathf.Abs(bridge - sample.Center.Y) < cell * .85f))
                    continue;
                foreach (var side in new[] { -1, 1 })
                {
                    if ((i + side * 2) % 5 == 0)
                        continue;
                    var edge = RiverEdge(sample, 7, side, true);
                    var span = new Vector2(cell * (1.25f + .13f * (i % 4)), cell * (1.15f + .18f * (i % 3)));
                    var material = (i + side) % 3 == 0 ? plants : texture;
                    DrawTextureRect(material, new Rect2(edge - span / 2, span), false, new Color(1, 1, 1, .83f));
                }
            }
        }
        // Landing aprons connect the dry paths to the bridge deck. Water is
        // drawn afterwards, so these do not invent additional traversable land.
        if (!Backdrop)
            foreach (var row in rows.Where(row => row.Bridge))
            {
                var deck = BridgeDeck(row.Start, row.End, row.Y);
                var y = deck.GetCenter().Y;
                var landings = new[] { deck.Position.X + 3, deck.End.X - 3 }
                    .Select(x => LandingOutline(new Vector2(x, y), Vector2.Right, 17, 13)).ToArray();
                DrawFeatheredSurface(landings, _path ??= ResourceLoader.Load<Texture2D>(Art.Path));
            }
        // Sky reflection fills the channel; a low-contrast shallows band
        // blends into the wet earth instead of a black artificial outline.
        DrawColoredPolygon(RiverRibbon(river, 1.5f), new Color("#434e46"));
        DrawColoredPolygon(RiverRibbon(river, -.5f), new Color("#526b60"));
        _water ??= ResourceLoader.Load<Texture2D>(Art.Water);
        DrawMaterial(RiverRibbon(river, -2.5f), _water, period: Art.WaterPeriod);
        if (!Backdrop)
            foreach (var row in rows.Where(row => row.Bridge))
                DrawBridge(BridgeDeck(row.Start, row.End, row.Y));
    }

    internal static List<(int Y, int Start, int End, bool Bridge)> RiverRows(string[] tiles, Vector2I size)
    {
        var rows = new List<(int Y, int Start, int End, bool Bridge)>();
        for (var y = 0; y < size.Y; y++)
        {
            var channel = Enumerable.Range(0, size.X)
                .Where(x => tiles[y * size.X + x] is "water" or "bridge").ToArray();
            if (channel.Length > 0)
                rows.Add((y, channel[0], channel[^1] + 1,
                    channel.All(x => tiles[y * size.X + x] == "bridge")));
        }
        return rows;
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
        var shape = point.Variation * (7.2f * Mathf.Sin(y * .035f + side * 2.1f)
            + 3.1f * Mathf.Sin(y * .095f + side));
        var shore = organicShore ? 9f * Mathf.Sin(y * .025f + side * 2)
            + 4f * Mathf.Sin(y * .083f + side) : 0;
        return point.Center + Vector2.Right * side * (point.HalfWidth + offset + shape + shore);
    }

    internal static Rect2 BridgeDeck(int start, int end, int row)
    {
        const float cell = BoardProjection.TileSize;
        return new Rect2(start * cell - 9, row * cell - 7, (end - start) * cell + 18, cell + 14);
    }

    private void DrawBridge(Rect2 deck)
    {
        _bridge ??= ResourceLoader.Load<Texture2D>(Art.Bridge);
        // A soft narrow bearing shadow below the deck, not a floating rectangle.
        var shadow = new Rect2(deck.Position + new Vector2(2, deck.Size.Y * .55f),
            new Vector2(deck.Size.X - 4, deck.Size.Y * .46f));
        DrawTextureRect(_bridgeShadow!, shadow, false, new Color(.16f, .23f, .19f, .38f));
        DrawTextureRect(_bridge, deck, false);
    }

    private void DrawTrails()
    {
        var paths = Art.Trails.SelectMany(trail => TrailOutline(
            Smooth(trail.Points.Select(CellPoint).ToArray(), 12), trail.Width));
        var clearings = Art.Clearings.Select(clearing => OrganicEllipse(clearing.Center, clearing.Radius));
        _path ??= ResourceLoader.Load<Texture2D>(Art.Path);
        DrawFeatheredSurface(paths.Concat(clearings).ToArray(), _path);
    }

    // Keep the interior continuous; the same registered material fades into the
    // meadow at its perimeter. Independent opaque splats produced isolated holes.
    private void DrawFeatheredSurface(Vector2[][] surfaces, Texture2D material, Color? tint = null)
    {
        var color = tint ?? (material == _path ? new Color(.93f, .96f, .91f) : Colors.White);
        var period = (material == _path ? Art.PathPeriod : material == _grass ? Art.GrassPeriod : null) is { } logical ? Vector2.One * logical : material.GetSize();
        var vertices = new List<Vector2>();
        var colors = new List<Color>();
        var indices = new List<int>();
        foreach (var polygon in surfaces)
        {
            var area = 0f;
            for (var i = 0; i < polygon.Length; i++)
                area += polygon[i].Cross(polygon[(i + 1) % polygon.Length]);
            var sign = Mathf.Sign(area);
            var first = vertices.Count;
            for (var i = 0; i < polygon.Length; i++)
            {
                var point = polygon[i];
                var before = (point - polygon[(i + polygon.Length - 1) % polygon.Length]).Normalized();
                var after = (polygon[(i + 1) % polygon.Length] - point).Normalized();
                var normal = new Vector2(before.Y + after.Y, -before.X - after.X).Normalized() * sign;
                var fade = 6f + 6f * Noise(point, .14f);
                vertices.Add(point);
                vertices.Add(point + normal * fade);
                colors.Add(color);
                colors.Add(new Color(color, 0));
                var a = first + i * 2;
                var b = first + ((i + 1) % polygon.Length) * 2;
                indices.AddRange([a, b, a + 1, a + 1, b, b + 1]);
            }
        }
        if (indices.Count > 0)
            RenderingServer.CanvasItemAddTriangleArray(GetCanvasItem(), indices.ToArray(),
                vertices.ToArray(), colors.ToArray(), vertices.Select(point => point / period).ToArray(),
                [], [], material.GetRid());

        // Submit all interiors after the feather so overlapping paths and
        // courtyards never reveal transparent seams at junctions.
        vertices.Clear();
        indices.Clear();
        foreach (var polygon in surfaces)
        {
            var triangles = Geometry2D.TriangulatePolygon(polygon);
            if (triangles.Length == 0)
                throw new InvalidOperationException("Invalid cartoon material polygon.");
            indices.AddRange(triangles.Select(index => index + vertices.Count));
            vertices.AddRange(polygon);
        }
        if (indices.Count > 0)
            RenderingServer.CanvasItemAddTriangleArray(GetCanvasItem(), indices.ToArray(), vertices.ToArray(),
                [color], vertices.Select(point => point / period).ToArray(), [], [], material.GetRid());
    }

    private static float Noise(Vector2 point, float frequency) =>
        .5f + .5f * Mathf.Sin(point.X * frequency + point.Y * (frequency * 1.37f) + Mathf.Sin(point.X * .071f - point.Y * .091f));

    private static Vector2[] LandingOutline(Vector2 centre, Vector2 tangent, float span, float depth)
    {
        var normal = tangent.Orthogonal();
        const int count = 18;
        return Enumerable.Range(0, count).Select(i =>
        {
            var angle = i * Mathf.Tau / count;
            var variation = .86f + .14f * Mathf.Sin(i * 2.31f);
            return centre + (tangent * (Mathf.Cos(angle) * span)
                + normal * (Mathf.Sin(angle) * depth)) * variation;
        }).ToArray();
    }

    private static Vector2 CellPoint(float[] point) => new Vector2(point[0], point[1]) * BoardProjection.TileSize;

    private void DrawMaterial(Vector2[] points, Texture2D texture, Color? tint = null, float? period = null) =>
        DrawPolygon(points, new[] { tint ?? Colors.White },
            points.Select(point => point / (period is { } logical ? Vector2.One * logical : texture.GetSize())).ToArray(), texture);

    private static Vector2[] OrganicEllipse(float[] centerCells, float[] radiusCells)
    {
        var center = CellPoint(centerCells);
        var radius = CellPoint(radiusCells);
        return Enumerable.Range(0, 40).Select(i =>
        {
            var angle = i * Mathf.Tau / 40;
            var irregular = 1 + .10f * Mathf.Sin(angle * 7 + 1) + .05f * Mathf.Cos(angle * 11);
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
