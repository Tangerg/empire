using System.Text.Json.Nodes;
using Empire.Application;
using Empire.Core.Engine;
using Empire.Core.Geometry;
using Empire.Core.Tactics;
using Empire.Core.Determinism;
using Empire.Presentation.Tactical;
using Godot;

namespace Empire.Presentation;

/// <summary>All three new pixel openings expose visible capture-site artwork as real canonical targets.</summary>
public partial class PixelSitePickingChecks : Node
{
    public override async void _Ready()
    {
        try
        {
            var engine = new BattleEngine(PresentationJson.Load<JsonArray>("res://data/content-packs.json"));
            var first = PresentationJson.Load<JsonArray>("res://data/grayflag-campaign-levels.json").OfType<JsonObject>().First();
            await Check(engine, first);
            foreach (var id in new[] { "candidate-02", "candidate-03" })
            {
                var opening = CampaignOpeningContent.Load(id);
                await Check(opening.Engine, opening.Level);
            }
            GetTree().Quit(0);
        }
        catch (Exception error)
        {
            GD.PushError(error.ToString());
            GetTree().Quit(1);
        }
    }

    private async Task Check(BattleEngine engine, JsonObject level)
    {
        var id = level["id"]!.GetValue<string>();
        var scene = AuthoredScene.Load($"res://data/scenes/{id}.json");
        var state = engine.CreateState(level);
        var unchanged = EcmaJson.Stringify(state);
        var rendering = BoardSceneRendering.Load(scene, level, state["map"]!.AsObject());
        var board = new BoardView { AnimationsEnabled = false };
        AddChild(board);
        try
        {
            var assets = AssetCatalog.Load(actorArtPath: scene.ActorArtPath);
            board.Configure(new(assets, EnvironmentCatalog.Load(),
                engine.Grids.Get(level["rules"]?["grid"]?.GetValue<string>() ?? "square4"), engine.Catalog, rendering.Plane), level, scene);
            board.ConfigureGround(rendering.Ground);
            board.ConfigureDynamicState();
            board.RenderState(state);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            var view = board.GetNode("AuthoredScene").GetChildren().OfType<PixelGroundView>().Single();
            if (board.RenderingIssueCount != 0 || view.Sites.Count == 0)
                throw new InvalidOperationException($"Missing authored site or rendering issue: {id}.");
            if (id == "c01-01")
            {
                CheckOpeningPicks(board);

                CheckScenicWaterBanks(board.Projection, view, state["map"]!.AsObject(), scene);
                CheckShoreCorners(state["map"]!.AsObject(), scene.PixelGroundPath!);
                CheckShoreContour(board.Projection, view, state["map"]!.AsObject());
                CheckMillAnchors(board, scene, state["map"]!.AsObject());
                CheckBridgeApproaches(state["map"]!.AsObject(), scene.PixelGroundPath!);
                CheckMountainRoadLinks(board.Projection, state["map"]!.AsObject(), scene.PixelGroundPath!);
                CheckPhysicalLayout(board, view, scene, state["map"]!.AsObject());
            }
            else if (PresentationJson.Load<PixelGroundDocument>(scene.PixelGroundPath!) is { } paused
                && (paused.OrganicShoreWidth is not null || paused.ShoreContourAmplitude is not null || paused.OpenBridgeSpans || paused.Stairs.Length != 0 || paused.Waterfalls.Length != 0))
                throw new InvalidOperationException("Only the C01 artist profile opts into the revised physical layout.");
            foreach (var site in view.Sites)
            {
                var entry = view.DepthEntries.Single(e => e.SelectionCell == site.Cell);
                var sprite = (Sprite2D)entry.Node;
                var rect = sprite.GetRect();
                var picked = false;
                // Sample the visible upper body, not just the ground diamond.
                // Real draw depth and opacity still govern the actual pick.
                for (var y = 1; y <= 10 && !picked; y++)
                    for (var x = 1; x < 20 && !picked; x++)
                    {
                        var point = sprite.ToGlobal(rect.Position + rect.Size * new Vector2(x/20f, y/20f));
                        picked = board.Pick(board.ToLocal(point)) == TacticalHit.Object(new(site.Cell.X, site.Cell.Y));
                    }
                if (!picked)
                    throw new InvalidOperationException($"No visible clickable site body: {id}/{site.Cell}.");
            }
            if (EcmaJson.Stringify(state) != unchanged)
                throw new InvalidOperationException($"Picking a scene advanced battle state: {id}.");
            GD.Print($"PIXEL_SITE_PICK_OK {id} sites={view.Sites.Count}");
        }
        finally
        {
            board.QueueFree();
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        }
    }

    // Count direct picks on the visible sprite, not an auxiliary marker or a
    // generous hit box. An isometric neighbour may cover part of a silhouette;
    // losing more than one sixth of the sprite in the opening is not acceptable.
    private static void CheckOpeningPicks(BoardView board)
    {
        var actors = board.FindChildren("Unit_*", "CanvasGroup", true, false).OfType<CanvasGroup>()
            .Where(actor => actor.HasMeta("unit_id")).ToArray();
        if (actors.Length == 0 || actors.Length != board.ProjectionUnitCount)
            throw new InvalidOperationException("The opening must render every projected actor.");
        var least = 1f;
        var obscured = new List<string>();
        foreach (var actor in actors)
        {
            var sprite = actor.GetNode<Sprite2D>("AuthoredSprite");
            var id = actor.GetMeta("unit_id").AsInt32();
            var rect = sprite.GetRect();
            var hits = 0;
            var samples = 0;
            var blocks = new Dictionary<string, int>();
            for (var y = rect.Position.Y + 1; y < rect.End.Y; y += 3)
                for (var x = rect.Position.X + 1; x < rect.End.X; x += 3)
                {
                    var point = new Vector2(x, y);
                    if (!sprite.IsPixelOpaque(point)) continue;
                    samples++;
                    var hit = board.Pick(board.ToLocal(sprite.ToGlobal(point)));
                    if (hit?.UnitId == id) hits++;
                    else
                    {
                        var key = hit?.ToString() ?? "prop/opaque edge";
                        blocks[key] = blocks.GetValueOrDefault(key) + 1;
                    }
                }
            if (samples == 0 || hits * 6 < samples * 5)
                obscured.Add($"{id} {hits}/{samples}: {string.Join(", ", blocks.Select(block => $"{block.Key} x{block.Value}"))}");
            least = Math.Min(least, (float)hits / samples);
        }
        if (obscured.Count != 0) throw new InvalidOperationException("C01 actor occlusion: " + string.Join("; ", obscured));
        GD.Print($"PIXEL_OPENING_PICKS_OK actors={actors.Length}; minimum direct body picks={least:P1}");
    }

    private static void CheckShoreContour(BoardProjection projection, PixelGroundView view, JsonObject map)
    {
        var size = new Vector2I(map["width"]!.GetValue<int>(), map["height"]!.GetValue<int>());
        var tiles = map["tiles"]!.AsArray().Select(tile => tile!.GetValue<string>()).ToArray();
        var elevations = map["elevation"]!.AsArray().Select(node => node!.GetValue<int>()).ToArray();
        var contour = view.ShoreContour(tiles, elevations, size) ?? throw new InvalidOperationException("Missing C01 natural shore contour.");
        var contoured = 0;
        var terrainFaceHits = 0;
        foreach (var group in projection.Faces.GroupBy(face => (face.HigherCell, face.LowerCell)))
        {
            if (!contour.Edges.Contains(GridStorage.EdgeKey(group.Key.HigherCell, group.Key.LowerCell))) continue;
            foreach (var face in group)
            {
                if (!Mathf.IsEqualApprox(face.ProjectedA.X, face.ProjectedD.X)
                    || !Mathf.IsEqualApprox(face.ProjectedB.X, face.ProjectedC.X))
                    throw new InvalidOperationException("A contoured shore cliff must join the same world coordinate above and below.");
                var midpoint = (face.ProjectedA + face.ProjectedB + face.ProjectedC + face.ProjectedD) / 4;
                var hit = projection.Pick(midpoint);
                if (hit is null || Math.Abs(hit.Depth - face.Depth) > 1f) continue;
                if (hit.Cell is not null)
                    throw new InvalidOperationException("A visible contoured cliff face must not select a ground tile behind it.");
                terrainFaceHits++;
            }
            var vertices = group.SelectMany(face => new[] { (Logical: face.LogicalA, Top: face.ProjectedA, Bottom: face.ProjectedD),
                (Logical: face.LogicalB, Top: face.ProjectedB, Bottom: face.ProjectedC) }).Distinct();
            var high = elevations[group.Key.HigherCell.Y * size.X + group.Key.HigherCell.X];
            var low = elevations[group.Key.LowerCell.Y * size.X + group.Key.LowerCell.X];
            foreach (var vertex in vertices)
            {
                var offset = Math.Abs(vertex.Top.X - projection.ProjectElevation(vertex.Logical, 0).X);
                if (offset <= .1f) continue;
                var lip = projection.SurfaceHeight(vertex.Logical, vertex.Top) / projection.ElevationStep;
                var foot = projection.SurfaceHeight(vertex.Logical, vertex.Bottom) / projection.ElevationStep;
                if (offset > contour.Amplitude + .01f || !(lip < high && lip > low) || Math.Abs(foot - low) > .01f
                    || !projection.Triangles.Any(triangle => triangle.Cell == group.Key.HigherCell
                        && (triangle.LogicalB == vertex.Logical && triangle.ProjectedB == vertex.Top
                            || triangle.LogicalC == vertex.Logical && triangle.ProjectedC == vertex.Top)))
                    throw new InvalidOperationException("River-bank geometry must be bounded and share the actual rendered surface fan.");
                contoured++;
            }
        }
        if (contoured == 0 || terrainFaceHits == 0)
            throw new InvalidOperationException($"White River Mill needs actual river-bank contour and a visible terrain-only pick, got {contoured} vertices and {terrainFaceHits} real face hits.");
        GD.Print($"PIXEL_SHORE_CONTOUR_OK {contoured} contoured visible edge vertices; {terrainFaceHits} directly picked cliff faces are not ground.");
    }

    private static void CheckPhysicalLayout(BoardView board, PixelGroundView view, AuthoredScene scene, JsonObject map)
    {
        var projection = board.Projection;
        var props = board.GetNode("AuthoredScene/AuthoredStanding").GetChildren().OfType<Sprite2D>().ToArray();
        var art = PresentationJson.Load<PixelGroundDocument>(scene.PixelGroundPath!);
        var width = map["width"]!.GetValue<int>();
        var elevation = map["elevation"]!.AsArray().Select(n=>n!.GetValue<int>()).ToArray();
        var composition = view.GetNode<Node2D>("PixelComposition");
        if (projection.BridgeSpans.Count != 1)
            throw new InvalidOperationException("White River Mill must have exactly one crossing; the northern dike stays on land.");
        foreach (var span in projection.BridgeSpans)
        {
            var frontFaces = projection.Faces.Where(f=>f.HigherCell.Y==span.Start.Y
                && f.HigherCell.X>=span.Start.X && f.HigherCell.X<span.Start.X+span.Length
                && f.LowerCell.Y==span.Start.Y+1).ToArray();
            var deck = elevation[span.Start.Y*width+span.Start.X];
            Vector2 At(float fraction, float height)
            {
                var logical = new Vector2(span.Start.X+span.Length*fraction,span.Start.Y+1)*BoardProjection.TileSize;
                return projection.ProjectElevation(logical,height);
            }
            var aperture = At(.5f,Mathf.Lerp(span.WaterElevation,deck,.35f));
            var pier = At(.06f,Mathf.Lerp(span.WaterElevation,deck,.35f));
            bool Covered(Vector2 point) => frontFaces.Any(face=>Geometry2D.IsPointInPolygon(point,
                [face.ProjectedA,face.ProjectedB,face.ProjectedC,face.ProjectedD]));
            if (frontFaces.Length==0 || Covered(aperture) || !Covered(pier))
                throw new InvalidOperationException($"Bridge {span.Start} needs a real opening and solid bank pier, not a painted wall.");
            var water = composition.GetNode<Polygon2D>($"BridgeWater_{span.Start.X}_{span.Start.Y}");
            if (water.Polygon.Length!=4 || !water.Polygon.Contains(At(0,span.WaterElevation))
                || !water.Polygon.Contains(At(1,span.WaterElevation)))
                throw new InvalidOperationException($"Bridge {span.Start} lacks continuous water beneath its deck.");
            var deckCell = span.Start;
            if (projection.Pick(projection.CellContact(deckCell))?.Cell != deckCell)
                throw new InvalidOperationException($"Bridge {span.Start} deck must remain a selectable real tile.");
            if (projection.Pick(aperture)?.Cell is { } picked && picked.Y==span.Start.Y
                && picked.X>=span.Start.X && picked.X<span.Start.X+span.Length)
                throw new InvalidOperationException("An open bridge aperture cannot select an elevated deck.");
            var bridge = composition.GetNode<Sprite2D>($"PixelBridge_{span.Start.X}_{span.Start.Y}");
            var railing = composition.GetNode<Sprite2D>($"PixelBridgeFront_{span.Start.X}_{span.Start.Y}");
            using var bridgeImage=bridge.Texture.GetImage(); using var railImage=railing.Texture.GetImage();
            bool Opaque(Sprite2D sprite,Image image,Vector2 point)
            {
                var local=sprite.ToLocal(composition.ToGlobal(point));
                var rect=sprite.GetRect();
                if (!rect.HasPoint(local)) return false;
                var pixel=(local-rect.Position)/rect.Size*image.GetSize();
                return image.GetPixel(Mathf.Clamp((int)pixel.X,0,image.GetWidth()-1),Mathf.Clamp((int)pixel.Y,0,image.GetHeight()-1)).A>.6f;
            }
            var foreground = props.Where(sprite => sprite.IsVisibleInTree() && sprite.ZIndex > bridge.ZIndex)
                .Select(sprite => new SpriteStandingVisual(sprite)).ToArray();
            bool Blocked(Vector2 point)
            {
                var global = composition.ToGlobal(point);
                return foreground.Any(item => item.GlobalBounds.HasPoint(global) && item.Covers(global));
            }
            if (Blocked(aperture))
                throw new InvalidOperationException($"A foreground prop blocks the bridge opening at {span.Start}.");
            var returns = new[] { "West", "East" }.Select(side => composition.GetNode<Polygon2D>(
                $"BridgeReturn_{span.Start.X}_{span.Start.Y}_{side}")).ToArray();
            // Look through the upper half of the arch, above the near river plane.
            // A high span needs a visible bank return behind its opening, not sky.
            var sightline = At(.48f, Mathf.Lerp(span.WaterElevation, deck, .65f));
            if (!Geometry2D.IsPointInPolygon(sightline, water.Polygon)
                && !returns.Any(side => Geometry2D.IsPointInPolygon(sightline, side.Polygon)))
                throw new InvalidOperationException($"The distant backdrop leaks through bridge {span.Start}.");
            var visibleColumns=0;
            for(var col=3;col<=7;col++)
            {
                var visible=false;
                for(var row=1;row<=5;row++)
                {
                    var point=At(col/10f,Mathf.Lerp(span.WaterElevation,deck,row/10f));
                    if (!Covered(point) && !Opaque(bridge,bridgeImage,point) && !Opaque(railing,railImage,point) && !Blocked(point))
                        visible=true;
                }
                if(visible)visibleColumns++;
            }
            if(visibleColumns<3)
                throw new InvalidOperationException($"The real bridge artwork obscures the arch opening at {span.Start}.");
        }
        if (scene.Placements.Any(item=>item.Id is "ruins-c01-stairs" or "ruins-c01-waterfall"))
            throw new InvalidOperationException("A terrain elevation feature must not also have a free-floating sprite.");
        foreach (var link in art.Stairs)
        {
            var root=composition.GetNode<Node2D>($"Stair_{link.Lower[0]}_{link.Lower[1]}_{link.Upper[0]}_{link.Upper[1]}");
            if (root.GetChildren().OfType<Polygon2D>().Count()!=8)
                throw new InvalidOperationException("Each physical staircase needs four treads and four risers.");
            var lower=new Coord(link.Lower[0],link.Lower[1]); var upper=new Coord(link.Upper[0],link.Upper[1]);
            if (projection.IsCliffEdge(lower,upper) || elevation[upper.Y*width+upper.X]!=elevation[lower.Y*width+lower.X]+1
                || projection.BridgeSpans.Any(span=>new[]{lower,upper}.Any(cell=>cell.Y==span.Start.Y
                    && cell.X>=span.Start.X && cell.X<span.Start.X+span.Length)))
                throw new InvalidOperationException("Stairs must align to their real climb without occupying a bridge deck.");
            foreach (var tread in root.GetChildren().OfType<Polygon2D>().Where(surface=>surface.Name.ToString().StartsWith("Tread_",StringComparison.Ordinal)))
            {
                var center=tread.Polygon.Aggregate(Vector2.Zero,(a,b)=>a+b)/tread.Polygon.Length;
                if (projection.Pick(center)?.Cell is not { } picked || picked!=lower && picked!=upper)
                    throw new InvalidOperationException($"Stair tread at {lower} -> {upper} has no corresponding real slope contact.");
            }
        }
        var roles = map["tiles"]!.AsArray().Select(tile=>art.Role(tile!.GetValue<string>())).ToArray();
        var height = map["height"]!.GetValue<int>();
        int Height(Coord cell) => elevation[cell.Y*width+cell.X];
        bool Water(Coord cell) => art.MaterialRole(roles[cell.Y*width+cell.X],cell.X,cell.Y)=="water";
        IEnumerable<Coord> Neighbors(Coord cell) => new[] { new Coord(cell.X-1,cell.Y), new Coord(cell.X+1,cell.Y),
            new Coord(cell.X,cell.Y-1), new Coord(cell.X,cell.Y+1) }
            .Where(next=>next.X>=0 && next.X<width && next.Y>=0 && next.Y<height);
        var spills = art.Waterfalls.Select(link=>(Upper:new Coord(link.Upper[0],link.Upper[1]),
            Lower:new Coord(link.Lower[0],link.Lower[1]))).ToHashSet();
        var headwaters = Enumerable.Range(0,height).SelectMany(y=>Enumerable.Range(0,width).Select(x=>new Coord(x,y)))
            .Where(cell=>Water(cell) && Height(cell)>0).ToArray();
        if (headwaters.Length==0)
            throw new InvalidOperationException("C01 needs a real elevated upstream water body.");
        foreach (var source in headwaters)
        {
            if (Neighbors(source).Any(next => Height(next) < Height(source)
                && (!Water(next) || !spills.Contains((source, next)))))
                throw new InvalidOperationException($"C01 headwater at {source} drains across a dry or unregistered edge.");
        }
        var underpasses = projection.BridgeSpans.SelectMany(span=>Enumerable.Range(span.Start.X,span.Length)
            .Select(x=>(Cell:new Coord(x,span.Start.Y),span.WaterElevation))).ToDictionary(item=>item.Cell,item=>item.WaterElevation);
        int? WaterLevel(Coord cell) => Water(cell) ? Height(cell)
            : underpasses.TryGetValue(cell,out var level) ? level : null;
        // The reservoir and spillway must actually drain beyond the map, rather
        // than become improbable flooded strips trapped behind scenic grass.
        bool DrainsBeyondBoard(Coord source)
        {
            var visited = new HashSet<Coord> { source };
            var pending = new Queue<Coord>();
            pending.Enqueue(source);
            while (pending.TryDequeue(out var current))
            {
                if (current.Y==height-1 && WaterLevel(current)==0) return true;
                foreach (var next in Neighbors(current))
                    if (WaterLevel(next) is { } level && (level==WaterLevel(current) || spills.Contains((current,next)))
                        && visited.Add(next))
                        pending.Enqueue(next);
            }
            return false;
        }
        var wetCells = Enumerable.Range(0, height).SelectMany(y => Enumerable.Range(0, width).Select(x => new Coord(x, y)))
            .Where(cell => WaterLevel(cell) is not null).ToArray();
        foreach (var source in wetCells)
            if (!DrainsBeyondBoard(source))
                throw new InvalidOperationException($"C01 watercourse at {source} has no continuous downhill outlet.");
        foreach (var link in art.Waterfalls)
        {
            var lower=new Coord(link.Lower[0],link.Lower[1]); var upper=new Coord(link.Upper[0],link.Upper[1]);
            var faces=projection.Faces.Where(face=>face.HigherCell==upper && face.LowerCell==lower).ToArray();
            var foot=faces.Select(face=>(face.ProjectedC+face.ProjectedD)*.5f).Aggregate(Vector2.Zero,(a,b)=>a+b)/faces.Length;
            var top=faces.Select(face=>(face.ProjectedA+face.ProjectedB)*.5f).Aggregate(Vector2.Zero,(a,b)=>a+b)/faces.Length;
            var sprite=composition.GetNode<Sprite2D>($"Waterfall_{upper.X}_{upper.Y}_{lower.X}_{lower.Y}");
            if (!sprite.Position.IsEqualApprox(foot) || !Mathf.IsEqualApprox(sprite.GetRect().Size.Y*sprite.Scale.Y,foot.Y-top.Y))
                throw new InvalidOperationException("A waterfall must connect the actual cliff top and foot.");
        }
        GD.Print($"PIXEL_PHYSICAL_LAYOUT_OK bridges={projection.BridgeSpans.Count}; stairs={art.Stairs.Length}; waterfalls={art.Waterfalls.Length}; connected headwaters={headwaters.Length}; draining water cells={wetCells.Length}; draining bridge cells={underpasses.Count}");
    }

    private static void CheckMountainRoadLinks(BoardProjection projection, JsonObject map, string artPath)
    {
        var art = PresentationJson.Load<PixelGroundDocument>(artPath);
        var width = map["width"]!.GetValue<int>();
        var tiles = map["tiles"]!.AsArray().Select(tile => art.Role(tile!.GetValue<string>())).ToArray();
        bool IsVisibleRoad(Coord cell)
        {
            var role = tiles[cell.Y * width + cell.X];
            return role is "road" or "bridge" || role == "plain"
                && art.Trails.Any(trail => PixelField.TrailOpacity(trail, projection.LogicalCellContact(cell)) > .5f);
        }
        foreach (var (from, to) in new[] { (new Coord(10, 3), new Coord(21, 3)),
            (new Coord(21, 3), new Coord(21, 6)), (new Coord(8, 12), new Coord(15, 12)) })
        {
            var cells = Enumerable.Range(0, Math.Abs(to.X - from.X) + Math.Abs(to.Y - from.Y) + 1)
                .Select(step => new Coord(from.X + step * Math.Sign(to.X - from.X),
                    from.Y + step * Math.Sign(to.Y - from.Y))).ToArray();
            if (!cells.All(IsVisibleRoad) || cells.Zip(cells.Skip(1)).Any(pair => projection.IsCliffEdge(pair.First, pair.Second)))
                throw new InvalidOperationException($"C01 mountain road {from} -> {to} must be a continuous path on the actual terrain.");
        }
        GD.Print("PIXEL_MOUNTAIN_ROADS_OK the dry dam crest, east stair, and stone bridge have continuous paths.");
    }

    private static void CheckBridgeApproaches(JsonObject map, string artPath)
    {
        var art = PresentationJson.Load<PixelGroundDocument>(artPath);
        var width = map["width"]!.GetValue<int>();
        var height = map["height"]!.GetValue<int>();
        var roles = map["tiles"]!.AsArray().Select(tile => art.Role(tile!.GetValue<string>())).ToArray();
        string Tile(int x, int y) => x >= 0 && y >= 0 && x < width && y < height ? roles[y*width+x] : "outside";
        var paths = CrossingRenderer.Topology(width, height, (x,y) => Tile(x,y) == "bridge",
            (x,y) => Tile(x,y) == "plain").SelectMany(crossing => crossing.Runs);
        var approaches = 0;
        foreach (var run in paths)
        {
            foreach (var cell in new[] { new BoardCell(run.Start.X - 1, run.Start.Y),
                new BoardCell(run.Start.X + run.Length, run.Start.Y) })
            {
                if (Tile(cell.X, cell.Y) != "plain") continue;
                var center = new Vector2(cell.X+.5f, cell.Y+.5f) * BoardProjection.TileSize;
                if (art.Trails.Max(trail => PixelField.TrailOpacity(trail, center)) < .5f)
                    throw new InvalidOperationException($"The C01 bridge at {run.Start} has an unmarked approach at {cell}.");
                approaches++;
            }
        }
        GD.Print($"PIXEL_BRIDGE_APPROACH_OK {approaches} unpaved approaches have continuous visual paths");
    }

    private static void CheckMillAnchors(BoardView board, AuthoredScene scene, JsonObject map)
    {
        var art = PresentationJson.Load<PixelGroundDocument>(scene.PixelGroundPath!);
        var width = map["width"]!.GetValue<int>();
        var tiles = map["tiles"]!.AsArray().Select(tile => art.Role(tile!.GetValue<string>())).ToArray();
        var supported = new HashSet<Coord>();
        var wetWheel = 0;
        for (var i = 0; i < scene.Placements.Count; i++)
        {
            var placement = scene.Placements[i];
            if (placement.Id is not { } id || !id.StartsWith("ruins-c01-mill-", StringComparison.Ordinal))
                continue;
            var contact = new Vector2((float)placement.X, (float)placement.Y + 1) * BoardProjection.TileSize;
            var footing = new Coord((int)placement.X, (int)(placement.Y + 1));
            var role = art.MaterialRole(tiles[footing.Y * width + footing.X], footing.X, footing.Y);
            var sprite = board.GetNode<Sprite2D>($"AuthoredScene/AuthoredStanding/Placement_{i}");
            if (!sprite.Position.IsEqualApprox(board.Projection.Project(contact)))
                throw new InvalidOperationException($"{id} detached from the canonical grade at {footing}.");
            if (id == "ruins-c01-mill-wheel")
            {
                if (role != "water") throw new InvalidOperationException("The operating mill wheel must reach the short headrace.");
                wetWheel++;
            }
            else if (role != "wall" || !supported.Add(footing))
                throw new InvalidOperationException($"{id} at {footing} requires its own solid, non-traversable foundation, not {role}.");
        }
        if (wetWheel != 1 || supported.Count < 6)
            throw new InvalidOperationException("The replacement milling district does not have its independent structural anchors.");
        GD.Print($"PIXEL_MILL_CONTACT_OK {supported.Count} separate foundations, one actual wet wheel");
    }

    private static void CheckShoreCorners(JsonObject map, string artPath)
    {
        var art = PresentationJson.Load<PixelGroundDocument>(artPath);
        var width = map["width"]!.GetValue<int>();
        var height = map["height"]!.GetValue<int>();
        var roles = map["tiles"]!.AsArray().Select(tile => art.Role(tile!.GetValue<string>())).ToArray();
        string Tile(int x, int y) => x >= 0 && y >= 0 && x < width && y < height
            ? art.MaterialRole(roles[y * width + x], x, y) : "outside";
        var covered = 0;
        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
            {
                if (roles[y * width + x] is not ("plain" or "forest")) continue;
                bool[] sides = [Tile(x-1,y) == "water", Tile(x+1,y) == "water", Tile(x,y-1) == "water", Tile(x,y+1) == "water"];
                bool[] corners = [Tile(x-1,y-1) == "water", Tile(x+1,y-1) == "water", Tile(x-1,y+1) == "water", Tile(x+1,y+1) == "water"];
                if (sides.Any(value => value) || !corners.Any(value => value)) continue;
                var start = new Vector2(x*32, y*32);
                var corner = Array.IndexOf(corners, true);
                var point = new Vector2(corner % 2 == 0 ? 1 : 31, corner / 2 == 0 ? 1 : 31);
                if (PixelField.LandShoreOpacity(art.OrganicShoreWidth, start, point, 32, sides, corners) <= 0
                    || PixelField.LandShoreOpacity(null, start, point, 32, sides, corners) != 0)
                    throw new InvalidOperationException($"C01 diagonal water contact is missing at {x},{y}.");
                covered++;
            }
        if (covered == 0)
            throw new InvalidOperationException("The actual C01 map no longer exercises any diagonal-only river contacts.");
        GD.Print($"PIXEL_SHORE_CORNER_OK {covered} playable dry corners");
    }

    private static void CheckScenicWaterBanks(BoardProjection projection, PixelGroundView view, JsonObject map, AuthoredScene scene)
    {
        var art = PresentationJson.Load<PixelGroundDocument>(scene.PixelGroundPath!);
        var width = map["width"]!.GetValue<int>();
        var roles = map["tiles"]!.AsArray().Select(tile => art.Role(tile!.GetValue<string>())).ToArray();
        string Role(Coord cell) => roles[cell.Y * width + cell.X];
        var scenicWaterContacts = projection.Faces
            .Where(face => Role(face.LowerCell) == "outside"
                && art.MaterialRole(Role(face.LowerCell), face.LowerCell.X, face.LowerCell.Y) == "water")
            .GroupBy(face => (face.HigherCell, face.LowerCell))
            .Select(group => group.Select(face => (face.ProjectedC + face.ProjectedD) * .5f)
                .Aggregate(Vector2.Zero, (left, right) => left + right) / group.Count())
            .ToArray();
        // Cliff-foot shelves anchored beside scenic water must use the same river
        // vocabulary as the playable river, without becoming clickable objects.
        var joined = view.DepthEntries.Any(entry => entry.Node.HasMeta("environment_cell")
            && art.RiverBankArt.Contains(entry.Node.GetMeta("environment_cell").AsString())
            && entry.SelectionCell is null
            && scenicWaterContacts.Any(contact => entry.Node.Position.DistanceTo(contact + Vector2.Down * 4) < .01f));
        var outletBanks = scene.Placements.Where(prop => art.RiverBankArt.Contains(prop.Id)).Count(prop =>
        {
            var cx = (int)prop.X;
            var cy = (int)(prop.Y + 1);
            return Role(new Coord(cx, cy)) == "outside" && art.MaterialRole("outside", cx, cy) == "water";
        });
        if (!joined && outletBanks < 2)
            throw new InvalidOperationException("The scenic outlet must have connected cliff-foot banks or an anchored pair of stepped shallows.");
        GD.Print("PIXEL_SCENIC_WATER_BANK_OK");
    }
}
