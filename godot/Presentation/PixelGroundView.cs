#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Empire.Core.Geometry;
using Empire.Core.State;
using Godot;

namespace Empire.Presentation;

public sealed record PixelTrail(float Width, float[][] Points);
public sealed record PixelBridgeArt(string Structure, string Front);
public sealed record PixelElevationLink(int[] Lower, int[] Upper);
public sealed record PixelStairLink(int[] Lower, int[] Upper, bool MasonryLandings = false);
public sealed class PixelGroundDocument
{
    public string Grass { get; init; } = "";
    public string Forest { get; init; } = "";
    public string Earth { get; init; } = "";
    public string Stone { get; init; } = "";
    public string Cliff { get; init; } = "";
    public string Water { get; init; } = "";
    public string Bridge { get; init; } = "";
    public Dictionary<int, PixelBridgeArt> HorizontalBridges { get; init; } = [];
    public string? WaterShader { get; init; }
    public string? StandingShader { get; init; }
    public string? SurfaceCoverageShader { get; init; }
    public string? FoamArt { get; init; }
    public string? StairArt { get; init; }
    public bool OrganicSeams { get; init; } = true;
    public bool OpenBridgeSpans { get; init; }

    // One registered ground basis for the stage, never a screen-space crop.
    public float GroundDepth { get; init; } = PixelGroundView.DefaultGroundDepth;

    public BoardPlane CreatePlane(Vector2 size, int minimumHeight, int maximumHeight)
    {
        if (!float.IsFinite(GroundDepth) || GroundDepth is < .12f or > .35f)
            throw new InvalidOperationException("Pixel ground depth must preserve a readable, invertible tile surface.");
        return PixelGroundView.CreatePlane(size, minimumHeight, maximumHeight, GroundDepth);
    }
    public bool WeatheredTracks { get; init; }
    public PixelStairLink[] Stairs { get; init; } = [];
    public PixelElevationLink[] Waterfalls { get; init; } = [];
    public string? WaterfallArt { get; init; }
    public string? WaterfallFlow { get; init; }
    public float? OrganicShoreWidth { get; init; }
    public float? ShoreContourAmplitude { get; init; }
    public Dictionary<string, string> TerrainRoles { get; init; } = new(StringComparer.Ordinal);
    public string[] ScenicTerrain { get; init; } = [];
    public string[] CliffLipArt { get; init; } = [];
    public string[] CliffFootArt { get; init; } = [];
    public string[] RiverBankArt { get; init; } = [];
    public string[] StoneLipArt { get; init; } = [];
    public string? StoneFootArt { get; init; }
    public PixelTrail[] Trails { get; init; } = [];
    public Dictionary<string, string> SiteArt { get; init; } = new(StringComparer.Ordinal);

    public string Role(string terrainId)
    {
        if (!TerrainRoles.TryGetValue(terrainId, out var role)
            || role is not ("outside" or "plain" or "forest" or "road" or "wall" or "water" or "bridge" or "site"))
            throw new InvalidOperationException($"Missing or invalid pixel material role for terrain '{terrainId}'.");
        return role;
    }

    internal string MaterialRole(string role, int x, int y)
    {
        if (role != "outside" || ScenicTerrain.Length == 0)
            return role;
        return ScenicTerrain[y][x] switch
        {
            'f' => "forest", 'g' => "plain", 'p' => "road", 'w' => "water", _ => "outside"
        };
    }
}

public partial class PixelGroundView : BoardGroundView
{
    private IReadOnlyList<SunCaster> _casters = [];
    private Node2D? _authoredGround;
    private Node2D? _composition;
    private ProjectedGround? _surface;
    private ShaderMaterial? _standing;
    private FieldShaderBindings _instanceShaders = null!;
    internal override void LightActor(Node2D actor, Vector2 foot)
    {
        if (_standing is null || _projection is null) return;
        var body = actor.GetNode<SpriteShadows>("AuthoredSprite/SourceSpriteShadows");
        ValleyLight.Receive(_instanceShaders, body, _standing, _projection, foot, body.Scale * body.GetParent<Sprite2D>().Scale, true);
    }
    internal override void LightSource(Vector2? foot) => _surface?.LightSource(foot);
    private BoardProjection? _projection;
    private string[]? _tiles;
    private PixelGroundDocument _art = null!;
    private EnvironmentCatalog _environment = null!;
    private ReadOnlyContent _content = null!;
    private ShadowCache _shadows = null!;
    private readonly List<TerrainDepthEntry> _depth = [];
    private readonly List<GroundSite> _sites = [];
    private readonly List<(Polygon2D Surface, float Depth)> _stairs = [];
    public override IReadOnlyList<string> Diagnostics => Array.Empty<string>();
    public override IReadOnlyList<TerrainDepthEntry> DepthEntries => _depth;
    public override IReadOnlyList<GroundSite> Sites => _sites;

    internal const float DefaultGroundDepth = .25f;

    public static BoardPlane Plane(Vector2 size, int minimumHeight, int maximumHeight) =>
        CreatePlane(size, minimumHeight, maximumHeight, DefaultGroundDepth);

    internal static BoardPlane CreatePlane(Vector2 size, int minimumHeight, int maximumHeight, float depth)
    {
        const float step = 16;
        return new(new(.5f, depth), new(-.5f, depth),
            new(size.Y * .5f, Math.Max(0, maximumHeight) * step),
            new((size.X + size.Y) * .5f, (size.X + size.Y) * depth
                + (Math.Max(0, maximumHeight) - Math.Min(0, minimumHeight)) * step), step);
    }

    public static BoardGroundFactory Factory(PixelGroundDocument art)
    {
        if (art.OrganicShoreWidth is { } width && (!(width > 0) || width > BoardProjection.TileSize / 2))
            throw new InvalidOperationException("Organic shore width must be positive and no more than half a tile.");
        if (art.ShoreContourAmplitude is { } amplitude && (!(amplitude > 0) || amplitude > BoardProjection.TileSize / 8))
            throw new InvalidOperationException("Shore contour amplitude must be positive and at most one eighth of a tile.");
        return (rules, _) => new PixelGroundView
        {
            Name = "PixelGround", _art = art, _environment = rules.Environment, _content = rules.Content,
            _shadows = rules.Shadows, _casters = rules.SunCasters, _instanceShaders = rules.InstanceShaders
        };
    }

    public override IReadOnlySet<Coord> ScenicCells(string[] tiles, Vector2I size)
    {
        foreach (var id in tiles.Distinct(StringComparer.Ordinal))
        {
            var definition = _content.Definition("terrains", id)
                ?? throw new InvalidOperationException($"Unknown terrain '{id}'.");
            var outside = definition.GetProperty("tags").EnumerateArray().Any(tag => tag.GetString() == "outside");
            if (outside != (_art.Role(id) == "outside"))
                throw new InvalidOperationException($"Pixel material role cannot change canonical outside terrain '{id}'.");
        }
        if (_art.ScenicTerrain.Length == 0) return new HashSet<Coord>();
        if (_art.ScenicTerrain.Length != size.Y || _art.ScenicTerrain.Any(row => row.Length != size.X))
            throw new InvalidOperationException("Scenic terrain must match the canonical map extent.");
        var cells = new HashSet<Coord>();
        for (var y = 0; y < size.Y; y++)
            for (var x = 0; x < size.X; x++)
            {
                var ch = _art.ScenicTerrain[y][x];
                if (ch == '_') continue;
                if (ch is not ('f' or 'g' or 'p' or 'w') || _art.Role(tiles[y * size.X + x]) != "outside")
                    throw new InvalidOperationException($"Invalid authored scenic tile at {x},{y}.");
                cells.Add(new Coord(x, y));
            }
        return cells;
    }

    internal override BoardShoreContour? ShoreContour(string[] tiles, int[] elevation, Vector2I size)
    {
        if (_art.ShoreContourAmplitude is not { } amplitude) return null;
        string Material(Coord cell) => _art.MaterialRole(_art.Role(tiles[cell.Y * size.X + cell.X]), cell.X, cell.Y);
        bool Natural(Coord cell) => Material(cell) is "plain" or "forest";
        bool Wet(Coord cell) => Material(cell) == "water";
        bool InBounds(Coord cell) => cell.X >= 0 && cell.Y >= 0 && cell.X < size.X && cell.Y < size.Y;
        IEnumerable<Coord> Adjacent(Coord cell) => new[] { new Coord(cell.X - 1, cell.Y), new Coord(cell.X + 1, cell.Y),
            new Coord(cell.X, cell.Y - 1), new Coord(cell.X, cell.Y + 1) }.Where(InBounds);
        bool BridgeLanding(Coord cell) => Adjacent(cell).Any(next => Material(next) == "bridge");
        var edges = new HashSet<string>(StringComparer.Ordinal);
        for (var y = 0; y < size.Y; y++)
            for (var x = 0; x < size.X; x++)
            {
                var bank = new Coord(x, y);
                if (!Natural(bank) || BridgeLanding(bank)) continue;
                foreach (var water in Adjacent(bank).Where(Wet))
                    if (!BridgeLanding(water)
                        && elevation[bank.Y * size.X + bank.X] > elevation[water.Y * size.X + water.X])
                        edges.Add(GridStorage.EdgeKey(bank, water));
            }
        return new(amplitude, edges);
    }

    internal override IReadOnlyList<BoardBridgeSpan> BridgeSpans(string[] tiles, int[] elevation, Vector2I size)
    {
        if (!_art.OpenBridgeSpans) return Array.Empty<BoardBridgeSpan>();
        string Role(int x, int y) => x >= 0 && x < size.X && y >= 0 && y < size.Y
            ? _art.MaterialRole(_art.Role(tiles[y*size.X+x]), x, y) : "outside";
        int Height(int x, int y) => elevation[y*size.X+x];
        var spans = new List<BoardBridgeSpan>();
        foreach (var run in CrossingRenderer.Topology(size.X, size.Y,
            (x,y) => Role(x,y) == "bridge", (x,y) => Role(x,y) == "plain").SelectMany(c => c.Runs))
        {
            if (!run.Horizontal || run.Start.Y <= 0 || run.Start.Y >= size.Y-1)
                throw new InvalidOperationException("An open bridge requires water on both sides of a horizontal run.");
            var waterHeight = Height(run.Start.X, run.Start.Y-1);
            var deckHeight = Height(run.Start.X, run.Start.Y);
            for (var x = run.Start.X; x < run.Start.X+run.Length; x++)
                if (Role(x,run.Start.Y-1) != "water" || Role(x,run.Start.Y+1) != "water"
                    || Height(x,run.Start.Y-1) != waterHeight || Height(x,run.Start.Y+1) != waterHeight
                    || Height(x,run.Start.Y) != deckHeight || deckHeight <= waterHeight)
                    throw new InvalidOperationException($"Bridge at {run.Start} must cross a continuous lower water surface.");
            foreach (var x in new[] { run.Start.X-1, run.Start.X+run.Length })
                if (Role(x,run.Start.Y) is "outside" or "water" or "bridge" || Height(x,run.Start.Y) != deckHeight)
                    throw new InvalidOperationException($"Bridge at {run.Start} must connect two level landings.");
            spans.Add(new(new Coord(run.Start.X,run.Start.Y), run.Length, waterHeight));
        }
        return spans.AsReadOnly();
    }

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
        var roles = tiles.Select(_art.Role).ToArray();
        var field = new PixelField { Art = _art, Roles = roles, MapSize = size, Elevation = elevation.ToArray() };
        string Material(Coord cell) => _art.MaterialRole(roles[cell.Y * size.X + cell.X], cell.X, cell.Y);
        bool NaturalTop(Coord cell) => Material(cell) is "plain" or "forest";
        var coverageShader = _art.SurfaceCoverageShader is { } coveragePath
            ? GD.Load<Shader>(coveragePath) ?? throw new InvalidOperationException($"Missing surface coverage shader: {coveragePath}")
            : null;
        var cutoutCoverage = coverageShader is null ? null : new ShaderMaterial { Shader = coverageShader };
        var stoneCoverage = coverageShader is null ? null : new ShaderMaterial { Shader = coverageShader };
        stoneCoverage?.SetShaderParameter("opaque_stone", true);
        var cliff = new CliffSurfaceMaterial(GD.Load<Texture2D>(_art.Cliff), new Vector2(224, 48),
            projection.Faces.Select(face => face.HigherCell).Where(cell => _art.OrganicSeams && NaturalTop(cell)).ToHashSet(), stoneCoverage);
        var next = new Node2D { Name = "PixelComposition" };
        var river = _art.WaterShader is { } shader && roles.Contains("water") ? GD.Load<Shader>(shader) : null;
        var course = river is not null && _art.Waterfalls.Length > 0
            ? new RiverCourse(size, cell => Material(cell) == "water", elevation, projection.BridgeSpans, _art.Waterfalls).MaterialPhase()
            : null;
        ShaderMaterial? underBridge = null;
        if (river is not null && projection.BridgeSpans.Count > 0)
        {
            underBridge = new ShaderMaterial { Shader = river };
            underBridge.SetShaderParameter("under_bridge", true);
        }
        foreach (var span in projection.BridgeSpans)
        {
            var start = new Vector2(span.Start.X, span.Start.Y) * BoardProjection.TileSize;
            var end = start + new Vector2(span.Length, 1) * BoardProjection.TileSize;
            Vector2[] corners = [start, new(end.X,start.Y), end, new(start.X,end.Y)];
            // The water under the spanning deck is scenery, never a second selectable
            // surface. It must sit behind the main terrain and the real arch faces.
            var underpass = new Polygon2D
            {
                Name = $"BridgeWater_{span.Start.X}_{span.Start.Y}",
                Polygon = corners.Select(point => projection.ProjectElevation(point, span.WaterElevation)).ToArray(),
                UV = corners.Select(point => point*2).ToArray(),
                Texture = GD.Load<Texture2D>(_art.Water),
                TextureRepeat = TextureRepeatEnum.Enabled, TextureFilter = TextureFilterEnum.Nearest,
                Material = underBridge,
                Color = underBridge is null ? new Color(.70f,.80f,.76f) : Colors.White,
                ZAsRelative = false, ZIndex = -4094
            };
            next.AddChild(underpass);

            // A high arch reveals the vertical ends of the two banks above the
            // low river plane. Without these returns a sightline under the deck
            // can reach the distant backdrop instead of the bridge abutment.
            var deck = elevation[span.Start.Y * size.X + span.Start.X];
            foreach (var x in new[] { start.X, end.X })
            {
                var back = new Vector2(x, start.Y);
                var front = new Vector2(x, end.Y);
                var rise = (deck - span.WaterElevation) * projection.ElevationStep;
                var scale = (Vector2)cliff.Texture.GetSize() / cliff.Period;
                var top = new Color(.29f, .34f, .44f);
                var foot = new Color(.50f, .59f, .68f);
                next.AddChild(new Polygon2D
                {
                    Name = $"BridgeReturn_{span.Start.X}_{span.Start.Y}_{(x == start.X ? "West" : "East")}",
                    Polygon = [projection.ProjectElevation(back, deck), projection.ProjectElevation(front, deck),
                        projection.ProjectElevation(front, span.WaterElevation), projection.ProjectElevation(back, span.WaterElevation)],
                    UV = [Vector2.Zero, new Vector2(BoardProjection.TileSize, 0) * scale,
                        new Vector2(BoardProjection.TileSize, rise) * scale, new Vector2(0, rise) * scale],
                    VertexColors = [top, top, foot, foot],
                    Texture = cliff.Texture, TextureFilter = TextureFilterEnum.Nearest, Material = cliff.Material,
                    ZAsRelative = false, ZIndex = underpass.ZIndex + 1
                });
            }
        }
        (Node2D Mask, Shader Shader)? waterSurface = null;
        if (river is not null)
            waterSurface = (new PixelField
            {
                Art = _art, Roles = roles, MapSize = size, Elevation = field.Elevation, WaterMask = true
            }, river);
        _standing = _art.StandingShader is { } path && river is not null
            ? new ShaderMaterial { Shader = GD.Load<Shader>(path) ?? throw new InvalidOperationException($"Missing relief shader: {path}") }
            : null;
        var surface = ProjectedGround.Create(new(projection, cliff), field, size, waterSurface,
            pixelArt: true, sunCasters: river is null ? null : _casters, standing: _standing, course: course,
            foam: _art.FoamArt is { } foamArt ? GD.Load<Texture2D>(foamArt) : null, underBridge: underBridge, instanceShaders: _instanceShaders);
        _surface = surface;
        next.AddChild(surface);
        if (_authoredGround is { } ground)
        {
            ground.GetParent().RemoveChild(ground);
            field.AddChild(ground);
        }
        _sites.Clear();
        _depth.Clear();
        _stairs.Clear();
        AddStairs(next, projection, roles, elevation, size);
        AddWaterfalls(next, projection, roles, elevation, size);
        // Dressing is registered against real visible faces, not a second terrain
        // model. It changes the silhouette without changing traversal or picking.
        foreach (var group in projection.Faces.GroupBy(face => (face.HigherCell, face.LowerCell)))
        {
            var face = group.First();
            var h = face.HigherCell; var l = face.LowerCell;
            var higherTile = roles[h.Y * size.X + h.X];
            // Real water and scenic continuations use the same material rule;
            // the latter remains outside the playable map.
            var lowerTile = Material(l);
            var natural = NaturalTop(h);
            var paved = higherTile is "road" or "wall" or "site";
            if (!natural && !paved) continue;
            // Remote scenic silhouettes already fade into the distant plate. Do
            // not leave opaque decorative tufts detached beyond that transition.
            if (roles[h.Y * size.X + h.X] == "outside")
            {
                var adjacentLand = false;
                for (var dy = -1; dy <= 1 && !adjacentLand; dy++)
                    for (var dx = -1; dx <= 1; dx++)
                    {
                        var x = h.X + dx; var y = h.Y + dy;
                        if (x >= 0 && x < size.X && y >= 0 && y < size.Y
                            && roles[y*size.X+x] is not ("outside" or "water"))
                        { adjacentLand = true; break; }
                    }
                if (!adjacentLand) continue;
            }
            var hash = unchecked((h.X * 73856093 ^ h.Y * 19349663 ^ l.X * 83492791 ^ l.Y * 961748941) & int.MaxValue);
            var faces = group.ToArray();
            var logical = faces.Select(item => (item.LogicalA + item.LogicalB) * .5f).Aggregate(Vector2.Zero, (a,b) => a+b) / faces.Length;
            var top = faces.Select(item => (item.ProjectedA + item.ProjectedB) * .5f).Aggregate(Vector2.Zero, (a,b) => a+b) / faces.Length;
            var bottom = faces.Select(item => (item.ProjectedC + item.ProjectedD) * .5f).Aggregate(Vector2.Zero, (a,b) => a+b) / faces.Length;
            var direction = face.ProjectedB - face.ProjectedA;
            var flip = direction.X * direction.Y < 0;
            var riverBank = lowerTile == "water";
            // Adjacent-cell hashes have correlated low bits; use higher bits for shoreline variants.
            var decorationHash = riverBank || paved ? hash >> 3 : hash;
            if (paved)
            {
                // A hard-cut paved terrace needs its own chipped coping, not grass over stone.
                // Every fragment follows the real cliff face and remains outside the picking model.
                var drop = bottom.Y - top.Y;
                if (lowerTile != "bridge" && drop >= 7 && _art.StoneLipArt.Length > 0 && decorationHash % 3 != 0)
                {
                    var chip = _environment.CreateSprite(_art.StoneLipArt[(decorationHash / 3) % _art.StoneLipArt.Length],
                        Math.Clamp(drop / 24f, .62f, 1.02f), flip);
                    chip.Position = top + Vector2.Down * 1.5f;
                    next.AddChild(chip);
                    _depth.Add(new(chip, logical, 0));
                }
                if (lowerTile != "bridge" && drop >= 18 && _art.StoneFootArt is { } rubble && decorationHash % 5 == 1)
                {
                    var fragment = _environment.CreateSprite(rubble, .82f, flip);
                    fragment.Position = bottom + Vector2.Down * 3;
                    next.AddChild(fragment);
                    _depth.Add(new(fragment, logical + new Vector2(2,2), 0));
                }
                continue;
            }
            if (_art.CliffLipArt.Length > 0 && decorationHash % (riverBank ? 2 : 3) == 0 && bottom.Y - top.Y >= 8)
            {
                var sprite = _environment.CreateSprite(_art.CliffLipArt[(decorationHash / 3) % _art.CliffLipArt.Length],
                    riverBank ? Math.Clamp((bottom.Y-top.Y)/16f,.9f,1.25f) : Math.Clamp((bottom.Y-top.Y)/19f,.58f,.92f), flip);
                sprite.Position = top + Vector2.Down * 1.5f;
                next.AddChild(sprite);
                _depth.Add(new(sprite, logical, 0));
            }
            // Natural foot shelves interrupt the tall, rectilinear water contact at selected
            // real shore faces. They are decorative terrain, not additional playable cells.
            if (riverBank && _art.RiverBankArt.Length > 0 && decorationHash % 4 == 2 && bottom.Y - top.Y >= 10)
            {
                var shelfFoot = bottom + Vector2.Down * 4;
                var shelfDepth = logical + new Vector2(3, 3);
                var shelfDrop = bottom.Y - top.Y;
                var shelfFlip = flip;
                if (_art.ShoreContourAmplitude is not null)
                {
                    // Organic banks are made of several small faces. Their average
                    // is not necessarily on the bank. Anchor on the longest actual segment
                    // so a shelf does not straddle the inside of a bend.
                    var footing = faces.MaxBy(item => item.ProjectedC.DistanceSquaredTo(item.ProjectedD))!;
                    var toe = (footing.ProjectedC + footing.ProjectedD) * .5f;
                    shelfFoot = toe + Vector2.Down;
                    shelfDepth = (footing.LogicalA + footing.LogicalB) * .5f + new Vector2(2, 2);
                    shelfDrop = toe.Y - (footing.ProjectedA.Y + footing.ProjectedB.Y) * .5f;
                    var bankEdge = footing.ProjectedB - footing.ProjectedA;
                    shelfFlip = bankEdge.X * bankEdge.Y < 0;
                }
                var sprite = _environment.CreateSprite(_art.RiverBankArt[(decorationHash / 4) % _art.RiverBankArt.Length],
                    Math.Clamp(shelfDrop / 24f, .74f, 1.1f), shelfFlip);
                sprite.Position = shelfFoot;
                next.AddChild(sprite);
                _depth.Add(new(sprite, shelfDepth, 0));
            }
            else if (_art.CliffFootArt.Length > 0 && decorationHash % (riverBank ? 2 : 5) == 0 && bottom.Y - top.Y >= 12)
            {
                var sprite = _environment.CreateSprite(_art.CliffFootArt[(decorationHash / 5) % _art.CliffFootArt.Length], riverBank ? .84f : .63f, flip);
                sprite.Position = bottom + Vector2.Down * (riverBank ? 1 : 2);
                next.AddChild(sprite);
                _depth.Add(new(sprite, logical + new Vector2(1,1), 0));
            }
        }
        bool TileIs(int x, int y, string type) => x >= 0 && y >= 0 && x < size.X && y < size.Y && roles[y * size.X + x] == type;
        var crossings = CrossingRenderer.Topology(size.X, size.Y, (x,y) => TileIs(x,y,"bridge"), (x,y) => TileIs(x,y,"plain"));
        foreach (var run in crossings.SelectMany(component => component.Runs))
        {
            if (!run.Horizontal || !_art.HorizontalBridges.TryGetValue(run.Length, out var art))
                throw new InvalidOperationException($"No authored pixel crossing for horizontal={run.Horizontal}, length={run.Length}.");
            var bridgeTexture = GD.Load<Texture2D>(art.Structure);
            var bridgeFront = GD.Load<Texture2D>(art.Front);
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
            _depth.Add(new(front, run.Pivot + new Vector2(run.Length * 16 - 1, 15), 0));
        }
        for (var i = 0; i < tiles.Length; i++)
        {
            if (!_art.SiteArt.TryGetValue(tiles[i], out var prop))
                continue;
            var cell = new Coord(i % size.X, i / size.X);
            var sprite = _environment.CreateSprite(prop);
            sprite.Position = projection.CellContact(cell);
            var frameSize = sprite.GetRect().Size * sprite.Scale.Abs();
            var contact = BoardLighting.CreateGroundContact(new Vector2(
                Mathf.Clamp(frameSize.X * .36f, 8, 28),
                Mathf.Clamp(frameSize.Y * .18f, 5, 14)).Round(), _shadows, painted: true);
            contact.Position = (contact.Position + new Vector2(2, -3)) / sprite.Scale.Abs();
            contact.Scale /= sprite.Scale.Abs();
            contact.TextureFilter = TextureFilterEnum.Nearest;
            sprite.AddChild(contact);
            next.AddChild(sprite);
            // The visible body is the affordance for this canonical capture site.
            // Hit testing still uses its actual alpha and the board's shared depth order,
            // so transparent corners and occluded actors are never selected through it.
            _depth.Add(new(sprite, projection.LogicalCellContact(cell), 1,
                new SpriteStandingVisual(sprite), cell));
            _sites.Add(new($"pixel-site-{cell.X}-{cell.Y}", cell, true));
        }
        if (cutoutCoverage is not null)
            foreach (var entry in _depth)
                if (entry.Node is Sprite2D { Material: null } sprite)
                    sprite.Material = cutoutCoverage;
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

    public override void ApplyDrawOrder()
    {
        if (_projection is null) return;
        foreach (var (surface, depth) in _stairs)
            surface.ZIndex = _projection.SurfaceDrawDepth(depth);
    }

    private static Coord FeatureCell(int[] point, Vector2I size)
    {
        if (point.Length != 2 || point[0] < 0 || point[1] < 0 || point[0] >= size.X || point[1] >= size.Y)
            throw new InvalidOperationException("Elevation feature endpoints must be in-bounds map cells.");
        return new(point[0], point[1]);
    }

    private void AddWaterfalls(Node2D parent, BoardProjection projection, string[] roles, int[] elevation, Vector2I size)
    {
        if (_art.Waterfalls.Length == 0) return;
        var art = _art.WaterfallArt ?? throw new InvalidOperationException("Waterfall edges need a registered waterfall material.");
        ShaderMaterial? flow = null;
        if (_art.WaterfallFlow is { } flowPath)
        {
            var foam = _art.FoamArt is { } foamPath ? GD.Load<Texture2D>(foamPath) : null;
            var shader = GD.Load<Shader>(flowPath);
            if (shader is null || foam is null)
                throw new InvalidOperationException("A flowing waterfall requires its authored foam and a valid material.");
            flow = new ShaderMaterial { Shader = shader };
            flow.SetShaderParameter("cascade_foam", foam);
        }
        var known = new HashSet<string>(StringComparer.Ordinal);
        foreach (var link in _art.Waterfalls)
        {
            var lower = FeatureCell(link.Lower,size);
            var upper = FeatureCell(link.Upper,size);
            string Role(Coord cell) => _art.MaterialRole(roles[cell.Y*size.X+cell.X],cell.X,cell.Y);
            var faces = projection.Faces.Where(face => face.HigherCell == upper && face.LowerCell == lower).ToArray();
            int Height(Coord cell) => elevation[cell.Y*size.X+cell.X];
            var feeder = new[] { new Coord(upper.X-1,upper.Y), new Coord(upper.X+1,upper.Y),
                new Coord(upper.X,upper.Y-1), new Coord(upper.X,upper.Y+1) }
                .Any(cell=>cell!=lower && cell.X>=0 && cell.X<size.X && cell.Y>=0 && cell.Y<size.Y
                    && Role(cell)=="water" && Height(cell)>=Height(upper));
            if (faces.Length == 0 || Role(lower) != "water" || Role(upper) != "water"
                || Height(upper)<=Height(lower) || !feeder || !known.Add(GridStorage.EdgeKey(lower,upper)))
                throw new InvalidOperationException($"Waterfall {upper} -> {lower} needs a real descending water-side cliff and an upper water feeder.");
            Vector2 Average(IEnumerable<Vector2> values) => values.Aggregate(Vector2.Zero,(a,b)=>a+b)/faces.Length;
            var top = Average(faces.Select(face=>(face.ProjectedA+face.ProjectedB)*.5f));
            var foot = Average(faces.Select(face=>(face.ProjectedC+face.ProjectedD)*.5f));
            var logical = Average(faces.Select(face=>(face.LogicalA+face.LogicalB)*.5f));
            var drop = foot.Y-top.Y;
            var direction = faces[0].ProjectedB-faces[0].ProjectedA;
            var sprite = _environment.CreateSprite(art, flip: direction.X*direction.Y < 0);
            var sourceHeight = sprite.GetRect().Size.Y*sprite.Scale.Y;
            sprite.Scale *= drop/sourceHeight;
            sprite.Position = foot;
            sprite.Name = $"Waterfall_{upper.X}_{upper.Y}_{lower.X}_{lower.Y}";
            if (flow is not null)
                _instanceShaders.Bind(sprite, flow, "cascade_length", drop, "source_phase", logical / BoardProjection.TileSize);
            parent.AddChild(sprite);
            _depth.Add(new(sprite,logical+Vector2.One,0));
        }
    }

    private void AddStairs(Node2D parent, BoardProjection projection, string[] roles, int[] elevation, Vector2I size)
    {
        var treads = new List<BoardStairTread>(_art.Stairs.Length * 4);
        projection.SetStairTreads(treads);
        if (_art.Stairs.Length == 0) return;
        var stone = GD.Load<Texture2D>(_art.StairArt ?? _art.Stone);
        var known = new HashSet<string>(StringComparer.Ordinal);
        foreach (var stair in _art.Stairs)
        {
            var lower = FeatureCell(stair.Lower,size);
            var upper = FeatureCell(stair.Upper,size);
            int Index(Coord cell) => cell.Y*size.X+cell.X;
            if (Math.Abs(lower.X-upper.X)+Math.Abs(lower.Y-upper.Y) != 1
                || elevation[Index(upper)] != elevation[Index(lower)]+1 || projection.IsCliffEdge(lower,upper)
                || roles[Index(lower)] is not ("plain" or "road" or "forest")
                || roles[Index(upper)] is not ("plain" or "road" or "forest")
                || !known.Add(GridStorage.EdgeKey(lower,upper)))
                throw new InvalidOperationException($"Stair {lower} -> {upper} must connect a real one-level walkable slope, never a bridge deck.");
            var root = new Node2D { Name = $"Stair_{lower.X}_{lower.Y}_{upper.X}_{upper.Y}" };
            parent.AddChild(root);
            var fromCenter = projection.LogicalCellContact(lower);
            var toCenter = projection.LogicalCellContact(upper);
            var direction = (toCenter-fromCenter).Normalized();
            // A built stair fills most of its lane, unlike the narrow hill paths.
            // The rendered tread and its real pick registration still use the same four corners.
            var halfWidth = stair.MasonryLandings ? .44f : .28f;
            var side = new Vector2(-direction.Y, direction.X) * BoardProjection.TileSize * halfWidth;
            // The center of both cells remains an unobstructed standing/landing
            // point. Fit every tread between the true projected slope endpoints.
            var from = fromCenter.Lerp(toCenter,.12f);
            var to = fromCenter.Lerp(toCenter,.88f);
            float Height(Vector2 at) => projection.SurfaceHeight(at, projection.Project(at))/projection.ElevationStep;
            var low = Height(from);
            var high = Height(to);
            if (high<=low) throw new InvalidOperationException($"Stair {lower} -> {upper} needs a rising projected slope.");
            const int steps = 4;
            for (var step = 0; step < steps; step++)
            {
                var front = from.Lerp(to,step/(float)steps);
                var back = from.Lerp(to,(step+1)/(float)steps);
                var center = (front+back)*.5f;
                var bottom = Mathf.Lerp(low,high,step/(float)steps);
                var top = Mathf.Lerp(low,high,(step+1)/(float)steps);
                var frontA = front-side; var frontB = front+side;
                var backA = back-side; var backB = back+side;
                var riser = new[] { projection.ProjectElevation(frontA,bottom), projection.ProjectElevation(frontB,bottom),
                    projection.ProjectElevation(frontB,top), projection.ProjectElevation(frontA,top) };
                var tread = new[] { projection.ProjectElevation(frontA,top), projection.ProjectElevation(frontB,top),
                    projection.ProjectElevation(backB,top), projection.ProjectElevation(backA,top) };
                AddSurface($"Riser_{step}",riser,
                    [frontA*3,frontB*3,frontB*3+new Vector2(0,12),frontA*3+new Vector2(0,12)],
                    new Color(.69f,.66f,.60f),front);
                AddSurface($"Tread_{step}",tread,[frontA*3,frontB*3,backB*3,backA*3],
                    step%2==0 ? new Color(1.04f,1.01f,.94f) : new Color(.98f,.96f,.90f),center);
                treads.Add(new(tread, [frontA, frontB, backB, backA], lower, upper, projection.Depth(center), stair.MasonryLandings));
            }

            void AddSurface(string name, Vector2[] polygon, Vector2[] uv, Color tint, Vector2 contact)
            {
                var surface = new Polygon2D { Name = name, Polygon = polygon, UV = uv,
                    Texture = stone, TextureRepeat = TextureRepeatEnum.Enabled,
                    TextureFilter = TextureFilterEnum.Nearest, Color = tint, ZAsRelative = false };
                var depth = projection.Depth(contact);
                surface.ZIndex = projection.SurfaceDrawDepth(depth);
                root.AddChild(surface);
                _stairs.Add((surface,depth));
            }
        }
    }
}

internal partial class PixelField : Node2D
{
    public PixelGroundDocument Art { get; init; } = null!;
    public string[] Roles { get; init; } = [];
    public Vector2I MapSize { get; init; }
    public int[] Elevation { get; init; } = [];
    public bool WaterMask { get; init; }
    private Texture2D? _grass, _forest, _earth, _stone, _water, _bridge, _masonry;

    public override void _Draw()
    {
        const int cell = (int)BoardProjection.TileSize;
        TextureFilter = TextureFilterEnum.Nearest;
        TextureRepeat = TextureRepeatEnum.Enabled;
        string Tile(int x, int y)
        {
            if (x < 0 || y < 0 || x >= MapSize.X || y >= MapSize.Y) return "outside";
            return Art.MaterialRole(Roles[y * MapSize.X + x], x, y);
        }
        void DrawShore(int x, int y, Vector2 start)
        {
            // Shallow margins are a continuous material on the low water surface.
            // Include corner neighbors so a concave shore wraps instead of leaving
            // isolated right-angle strips. Traversal still uses the canonical cells.
            bool Bank(int bx, int by) => Tile(bx, by) is not ("water" or "bridge" or "outside");
            bool[] banks = [Bank(x-1,y), Bank(x+1,y), Bank(x,y-1), Bank(x,y+1)];
            bool[] corners = [Bank(x-1,y-1), Bank(x+1,y-1), Bank(x-1,y+1), Bank(x+1,y+1)];
            if (banks.Any(value => value) || corners.Any(value => value))
            {
                const int shoreStep = 2;
                for (var py = 0; py < cell; py += shoreStep)
                    for (var px = 0; px < cell; px += shoreStep)
                    {
                        var point = new Vector2(px + 1, py + 1);
                        var dist = ContactDistance(point, cell, banks, corners);
                        var irregular = ShoreVariation(start + point);
                        var margin = 1f - Mathf.SmoothStep(1, 11, dist + irregular);
                        var contact = 1f - Mathf.SmoothStep(0, 3.8f, dist + irregular * .45f);
                        var patch = new Rect2(start + new Vector2(px,py), Vector2.One * shoreStep);
                        if (WaterMask)
                        {
                            if (margin > 0 || contact > 0) DrawRect(patch, new Color(1, margin, contact));
                        }
                        else
                        {
                            if (margin > 0) DrawRect(patch, new Color(.45f,.61f,.39f,margin*.30f));
                            if (contact > 0) DrawRect(patch, new Color(.16f,.28f,.21f,contact*.42f));
                        }
                    }
            }
        }

        if (WaterMask)
        {
            // The same wet/dry contacts drive both banks and ripples. No extra
            // per-frame texture samples, nor a second outline painted on the map.
            for (var y = 0; y < MapSize.Y; y++)
                for (var x = 0; x < MapSize.X; x++)
                {
                    var type = Tile(x, y);
                    if (type == "outside") continue;
                    var area = new Rect2(x * cell, y * cell, cell, cell);
                    if (type == "water")
                    {
                        DrawRect(area, Colors.Red);
                        DrawShore(x, y, area.Position);
                    }
                    else
                    {
                        // Dry surfaces carry their authored altitude; never tint a deck as a bank.
                        DrawRect(area, new Color(0, Elevation[y * MapSize.X + x] / 4f, type == "bridge" ? 1 : 0));
                    }
                }
            return;
        }
        // Stepped masonry is one authored landmark. Its two square platforms come
        // from the traversal endpoints and sample the same existing artwork as the stair.
        // No second navigation cell or graphic grid is defined by the material.
        var masonryCells = Art.Stairs.Where(stair => stair.MasonryLandings)
            .SelectMany(stair => new[] { stair.Lower, stair.Upper })
            .Select(cell => new Vector2I(cell[0], cell[1])).ToHashSet();
        var masonry = masonryCells.Count == 0 ? null : _masonry ??= GD.Load<Texture2D>(Art.StairArt ?? Art.Stone);
        var grass = _grass ??= GD.Load<Texture2D>(Art.Grass);
        var forest = _forest ??= GD.Load<Texture2D>(Art.Forest);
        var earth = _earth ??= GD.Load<Texture2D>(Art.Earth);
        var stone = _stone ??= GD.Load<Texture2D>(Art.Stone);
        var water = Roles.Contains("water") || Art.ScenicTerrain.Any(row => row.Contains('w'))
            ? _water ??= GD.Load<Texture2D>(Art.Water) : null;
        var bridge = Roles.Contains("bridge") ? _bridge ??= GD.Load<Texture2D>(Art.Bridge) : null;
        // Batch the authored paths into local candidates; never send every
        // two-pixel sample of the valley through every segment of every road.
        var paths = Art.Trails.Select(t => (Trail:t, Reach:TrackBounds(t))).ToArray();
        var nearby = new List<PixelTrail>();
        void Fill(Texture2D texture, Rect2 area, Color? tint = null)
        {
            // Retain material phase across adjacent cells, rather than restarting every tile.
            // Flagstones read at a human-scale cadence, while the broader
            // meadow and forest textures keep their natural landscape scale.
            var density = texture == bridge ? 1f : texture == stone || texture == masonry ? 3f : 2f;
            var sample = new Rect2(area.Position * density, area.Size * density);
            DrawTextureRectRegion(texture, area, sample, tint ?? Colors.White, false, false);
        }

        for (var y = 0; y < MapSize.Y; y++)
            for (var x = 0; x < MapSize.X; x++)
            {
                var type = Tile(x, y);
                var start = new Vector2(x * cell, y * cell);
                var area = new Rect2(start, new Vector2(cell, cell));
                if (type == "outside") continue;
                var material = type switch
                {
                    "water" => water!,
                    "forest" => Art.OrganicSeams ? grass : forest,
                    "wall" or "road" => stone,
                    "bridge" => bridge!,
                    "site" => earth,
                    _ => grass
                };
                var height = Elevation[y * MapSize.X + x];
                var tint = height switch { 2 => new Color(1.02f, 1.04f, .99f), 3 => new Color(1.04f, 1.03f, .99f), _ => Colors.White };
                var scenic = Roles[y * MapSize.X + x] == "outside";
                if (masonry is not null && masonryCells.Contains(new Vector2I(x, y)))
                {
                    Fill(masonry, area, tint);
                    continue;
                }
                if (scenic && type != "water") tint *= new Color(.92f, .95f, .91f, 1);
                if (scenic)
                {
                    // Only the remote scenery fades; the true playable/scenic seam
                    // stays on the shared heightfield at full opacity.
                    var nearPlayable = false;
                    for (var dy = -2; dy <= 2 && !nearPlayable; dy++)
                        for (var dx = -2; dx <= 2; dx++)
                        {
                            var nx = x + dx; var ny = y + dy;
                            if (nx >= 0 && nx < MapSize.X && ny >= 0 && ny < MapSize.Y
                                && Roles[ny * MapSize.X + nx] is not ("outside" or "water"))
                            { nearPlayable = true; break; }
                        }
                    var edge = Math.Min(Math.Min(x, MapSize.X - x - 1), Math.Min(y, MapSize.Y - y - 1));
                    if (!nearPlayable || edge < 2)
                    {
                        var distantMaterial = type == "forest" ? forest : material;
                        if (edge >= 2) Fill(distantMaterial, area, tint);
                        else
                        {
                            const int fadeStep = 4;
                            for (var py = 0; py < cell; py += fadeStep)
                                for (var px = 0; px < cell; px += fadeStep)
                                {
                                    var point = start + new Vector2(px + 2, py + 2);
                                    var distance = Math.Min(Math.Min(point.X, MapSize.X * cell - point.X),
                                        Math.Min(point.Y, MapSize.Y * cell - point.Y));
                                    var phase = point.X * .13f + point.Y * .21f;
                                    var shoulder = cell * (1.8f + .35f * Mathf.Sin(phase) + .15f * Mathf.Sin(phase * 2.17f));
                                    var opacity = Mathf.SmoothStep(0, shoulder, distance);
                                    var color = new Color(tint.R, tint.G, tint.B, opacity);
                                    Fill(distantMaterial, new Rect2(start + new Vector2(px,py), Vector2.One * fadeStep), color);
                                }
                        }
                        continue;
                    }
                }
                if (type == "water")
                {
                    // At a scenic perimeter, dissolve the water into the distant gorge instead
                    // of ending it in a bright rectangular game-board edge. Canonical tiles stay intact.
                    var open = new bool[] { Tile(x - 1, y) == "outside", Tile(x + 1, y) == "outside",
                        Tile(x, y - 1) == "outside", Tile(x, y + 1) == "outside" };
                    if (open.Any(value => value))
                    {
                        const int sampleStep = 2;
                        for (var py = 0; py < cell; py += sampleStep)
                            for (var px = 0; px < cell; px += sampleStep)
                            {
                                var distance = Math.Min(Math.Min(open[0] ? px + 1 : cell, open[1] ? cell - px - 1 : cell),
                                    Math.Min(open[2] ? py + 1 : cell, open[3] ? cell - py - 1 : cell));
                                var alpha = Mathf.SmoothStep(0, 22, distance);
                                Fill(water!, new Rect2(start + new Vector2(px, py), Vector2.One * sampleStep),
                                    new Color(tint.R, tint.G, tint.B, alpha));
                            }
                    }
                    else Fill(water!, area, tint);
                    if (Art.WaterShader is null) DrawShore(x, y, start);
                    continue;
                }
                Fill(material, area, tint);
                if (type is "bridge" or "wall") continue;
                if (Art.OrganicSeams && type is ("plain" or "forest"))
                {
                    bool[] wet = [Tile(x-1,y) == "water", Tile(x+1,y) == "water",
                        Tile(x,y-1) == "water", Tile(x,y+1) == "water"];
                    var organicWidth = Art.OrganicShoreWidth;
                    bool[] corners = organicWidth is not null
                        ? [Tile(x-1,y-1) == "water", Tile(x+1,y-1) == "water",
                            Tile(x-1,y+1) == "water", Tile(x+1,y+1) == "water"]
                        : [false, false, false, false];
                    if (wet.Any(value => value) || corners.Any(value => value))
                    {
                        const int bankStep = 2;
                        for (var py = 0; py < cell; py += bankStep)
                            for (var px = 0; px < cell; px += bankStep)
                            {
                                var point = new Vector2(px+1, py+1);
                                var opacity = LandShoreOpacity(organicWidth, start, point, cell, wet, corners);
                                if (opacity > 0) Fill(earth, new Rect2(start + new Vector2(px,py),
                                    Vector2.One * bankStep), new Color(tint.R,tint.G,tint.B,opacity));
                            }
                    }
                }

                // Art contact is independent from terrain identity: forest canopies have
                // irregular soft-edged ground contacts and worn paving meets grass in drifts.
                if (Art.OrganicSeams && type is ("forest" or "road" or "site"))
                {
                    var forestTile = type == "forest";
                    var siteTile = type is "site";
                    bool IsSeam(string neighbor) => forestTile
                        ? neighbor != "forest"
                        : neighbor is "plain" or "forest";
                    bool[] seam = [IsSeam(Tile(x-1,y)), IsSeam(Tile(x+1,y)),
                        IsSeam(Tile(x,y-1)), IsSeam(Tile(x,y+1))];
                    bool[] corners = [IsSeam(Tile(x-1,y-1)), IsSeam(Tile(x+1,y-1)),
                        IsSeam(Tile(x-1,y+1)), IsSeam(Tile(x+1,y+1))];
                    if (forestTile || seam.Any(value => value) || corners.Any(value => value))
                    {
                        const int seamStep = 2;
                        for (var py = 0; py < cell; py += seamStep)
                            for (var px = 0; px < cell; px += seamStep)
                            {
                                var dist = ContactDistance(new Vector2(px+1, py+1), cell, seam, corners);
                                var phase = (x * cell + px) * .21f + (y * cell + py) * .12f;
                                var variation = 4.2f * Mathf.Sin(phase) + 1.8f * Mathf.Sin(phase * 2.3f);
                                var alpha = forestTile
                                    ? Mathf.SmoothStep(0, 15, dist + variation - 2)
                                    : 1 - Mathf.SmoothStep(0, siteTile ? 12 : 10, dist + variation);
                                if (alpha <= 0) continue;
                                Fill(forestTile ? forest : grass, new Rect2(start + new Vector2(px,py),
                                    Vector2.One * seamStep), new Color(tint.R,tint.G,tint.B,alpha));
                            }
                    }
                }
                // Worn footpaths connect authored landmarks across legal open grass.
                // Feather the shoulders into the same continuous material instead
                // of carving a second hard-edged road or changing terrain identity.
                if (scenic || type != "plain" && !(Art.WeatheredTracks && type == "road")) continue;
                nearby.Clear();
                foreach (var path in paths)
                    if (area.Intersects(path.Reach)) nearby.Add(path.Trail);
                if (nearby.Count == 0) continue;
                // Broken pavers continue into the hard shoulder of the track
                // only at a real, level road junction. No stair or false ford.
                bool Junction(int cx, int cy) => Art.WeatheredTracks && cx >= 0 && cx < MapSize.X && cy >= 0 && cy < MapSize.Y
                    && Elevation[cy * MapSize.X + cx] == height
                    && Roles[cy * MapSize.X + cx] == (type == "plain" ? "road" : "plain");
                bool[] apron = [Junction(x-1,y), Junction(x+1,y), Junction(x,y-1), Junction(x,y+1)];
                var transition = apron.Any(v => v);
                if (type == "road" && !transition) continue;
                const int trailStep = 2;
                for (var py = 0; py < cell; py += trailStep)
                    for (var px = 0; px < cell; px += trailStep)
                    {
                        var at = start + new Vector2(px + 1, py + 1);
                        var opacity = 0f;
                        foreach (var trail in nearby) opacity = Math.Max(opacity, TrailOpacity(trail, at));
                        if (opacity <= 0) continue;
                        var patch = new Rect2(start + new Vector2(px, py), Vector2.One * trailStep);
                        var wear = 0f;
                        if (transition)
                        {
                            var edge = ContactDistance(at - start, cell, apron, Array.Empty<bool>());
                            var chip = Mathf.Sin(at.X * .37f - at.Y * .54f) + .6f * Mathf.Sin(at.X * .86f);
                            wear = 1f - Mathf.SmoothStep(0, 18, edge + 3f * chip);
                        }
                        var dirt = type == "road" ? opacity * wear * .74f : opacity;
                        if (dirt > 0) Fill(earth, patch, new Color(tint.R, tint.G, tint.B, dirt));
                        if (type == "plain" && wear > 0)
                            Fill(stone, patch, new Color(tint.R, tint.G, tint.B, wear * opacity * .56f));
                    }
            }

    }

    internal static float LandShoreOpacity(float? organicWidth, Vector2 start, Vector2 point,
        int cell, bool[] sides, bool[] corners)
    {
        var distance = ContactDistance(point, cell, sides, organicWidth is null ? Array.Empty<bool>() : corners);
        var irregular = organicWidth is not null ? ShoreVariation(start + point)
            : 2 * Mathf.Sin((start.X+point.X-1)*.14f + (start.Y+point.Y-1)*.18f);
        return (1 - Mathf.SmoothStep(0, organicWidth ?? 6, distance + irregular)) * .38f;
    }

    internal static float ContactDistance(Vector2 point, int cell, bool[] sides, bool[] corners)
    {
        var distance = Mathf.Min(Mathf.Min(sides[0] ? point.X : cell, sides[1] ? cell-point.X : cell),
            Mathf.Min(sides[2] ? point.Y : cell, sides[3] ? cell-point.Y : cell));
        for (var corner = 0; corner < corners.Length; corner++)
            if (corners[corner])
                distance = Math.Min(distance, point.DistanceTo(new Vector2(corner % 2 * cell, corner / 2 * cell)));
        return distance;
    }

    private static float ShoreVariation(Vector2 point)
    {
        var phase = point.X * .13f + point.Y * .19f;
        return 2.3f * Mathf.Sin(phase) + 1.4f * Mathf.Sin(phase * 2.21f);
    }

    private static Rect2 TrackBounds(PixelTrail trail)
    {
        var first = trail.Points[0];
        var bounds = new Rect2(new Vector2(first[0], first[1]) * BoardProjection.TileSize, Vector2.Zero);
        foreach (var vertex in trail.Points)
            bounds = bounds.Expand(new Vector2(vertex[0], vertex[1]) * BoardProjection.TileSize);
        return bounds.Grow(trail.Width * .68f + 1.5f);
    }

    internal static float TrailOpacity(PixelTrail trail, Vector2 point)
    {
        var distance = float.PositiveInfinity;
        for (var i = 1; i < trail.Points.Length; i++)
        {
            var from = new Vector2(trail.Points[i - 1][0], trail.Points[i - 1][1]) * BoardProjection.TileSize;
            var to = new Vector2(trail.Points[i][0], trail.Points[i][1]) * BoardProjection.TileSize;
            var axis = to - from;
            var length = axis.LengthSquared();
            var t = length == 0 ? 0 : Mathf.Clamp((point - from).Dot(axis) / length, 0, 1);
            distance = Math.Min(distance, (from + axis * t).DistanceSquaredTo(point));
        }
        var irregular = Mathf.Sin(point.X * .13f + point.Y * .19f) * 1.5f;
        return .83f * (1 - Mathf.SmoothStep(trail.Width * .23f, trail.Width * .68f, Mathf.Sqrt(distance) + irregular));
    }
}
