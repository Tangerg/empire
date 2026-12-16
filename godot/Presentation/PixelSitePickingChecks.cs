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
                CheckCoveredStop(board);
                CheckConditionalMarkerTextures(board, scene, state);
                CheckScenicWaterBanks(board.Projection, view, state["map"]!.AsObject(), scene.PixelGroundPath!);
                CheckShoreCorners(state["map"]!.AsObject(), scene.PixelGroundPath!);
                CheckShoreContour(board.Projection, view, state["map"]!.AsObject());
                CheckSceneryContacts(board, scene, new TacticalBattlefield(state, engine.Catalog), assets, level);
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

    private static void CheckConditionalMarkerTextures(BoardView board, AuthoredScene scene, JsonObject state)
    {
        var art = scene.BattleArt?.Markers ?? throw new InvalidOperationException("First-level marker art is not bound.");
        // Departures in the live first level carry fallenUnit and use the
        // verified common equipment. Exercise the two conditional-only
        // presentation routes on a detached state, not by modifying a battle.
        var fixture = state.DeepClone().AsObject();
        var entries = new[] { (Kind: "transport_wreck", Path: art.Transport), (Kind: "evidence", Path: art.Evidence) };
        foreach (var (kind, _) in entries)
            fixture["markers"]!.AsArray().Add(new JsonObject
            {
                ["id"] = fixture["markers"]!.AsArray().Count + 1,
                ["kind"] = kind, ["owner"] = 1,
                ["at"] = new JsonObject { ["x"] = 5, ["y"] = 14 }
            });
        try
        {
            board.RenderState(fixture);
            foreach (var (kind, path) in entries)
            {
                var node = board.FindChildren("Marker_*", "Node2D", true, false).OfType<Node2D>()
                    .Single(node => node.HasMeta("marker_kind") && node.GetMeta("marker_kind").AsString() == kind);
                if (node.GetNode<Sprite2D>("AuthoredMarker").Texture.ResourcePath != path ||
                    node.HasNode("RuleDerivedMarker") || !path.Contains("/imagegen/"))
                    throw new InvalidOperationException($"The first-level conditional marker {kind} must use its authored scene sprite.");
            }
            GD.Print("PIXEL_CONDITIONAL_MARKER_ART_OK (detached state; not a scripted occurrence)");
        }
        finally { board.RenderState(state); }
    }

    private static void CheckCoveredStop(BoardView board)
    {
        var at = board.Projection.CellCenter(new Coord(4, 14));
        var stop = new BoardCell(4, 14);
        var actor = new BoardCell(5, 15);
        var idle = new TacticalSelectionOverlay(null, null, [], [], [], [], [], null, []);
        var prior = board.Pick(at);
        if (prior is not { Kind: TacticalHitKind.Unit } || prior.Cell != actor)
            throw new InvalidOperationException("The rear crossing fixture should begin behind the commander.");
        board.ShowTacticalEmphasis(idle with { Selected = actor, Move = [actor, stop] });
        if (board.FindChild("MovePin_4_14", true, false) is not Sprite2D { Texture: not null })
            throw new InvalidOperationException("The first-level occluded stop must display authored art independently of its pick polygon.");
        board.AnimationsEnabled = true;
        for (var frame = 0; frame < 10; frame++)
        {
            var actorNodes = board.FindChildren("Unit_*", "CanvasGroup", true, false).OfType<CanvasGroup>();
            var figure = actorNodes.Single(node => node.HasMeta("unit_id") && node.GetMeta("unit_id").AsInt32() == prior.UnitId)
                .GetNode<Sprite2D>("AuthoredSprite");
            var bounds = figure.GetRect();
            var directPixels = 0;
            for (var y = bounds.Position.Y + 2; y < bounds.End.Y; y += 3)
                for (var x = bounds.Position.X + 2; x < bounds.End.X; x += 3)
                {
                    var pixel = new Vector2(x, y);
                    if (figure.IsPixelOpaque(pixel) && board.Pick(board.ToLocal(figure.ToGlobal(pixel))) == prior)
                        directPixels++;
                }
            if (board.Pick(at) != TacticalHit.Ground(stop) || directPixels < 16)
                throw new InvalidOperationException($"The marked stop and acting unit must stay separate across frames; picked {board.Pick(at)}; {directPixels} direct actor samples.");
            board.AdvancePresentation(.18);
        }
        board.AnimationsEnabled = false;
        board.ShowTacticalEmphasis(idle);
        if (board.Pick(at) != prior || board.FindChild("MovePin_*", true, false) is not null)
            throw new InvalidOperationException("An expired movement overlay cannot steal a character click.");
        GD.Print("PIXEL_COVERED_STOP_OK living silhouette, 10 idle samples, cancel restores direct character pick.");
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
        foreach (var actor in actors)
        {
            var sprite = actor.GetNode<Sprite2D>("AuthoredSprite");
            var id = actor.GetMeta("unit_id").AsInt32();
            var rect = sprite.GetRect();
            var hits = 0;
            var samples = 0;
            for (var y = rect.Position.Y + 1; y < rect.End.Y; y += 3)
                for (var x = rect.Position.X + 1; x < rect.End.X; x += 3)
                {
                    var point = new Vector2(x, y);
                    if (!sprite.IsPixelOpaque(point)) continue;
                    samples++;
                    if (board.Pick(board.ToLocal(sprite.ToGlobal(point)))?.UnitId == id) hits++;
                }
            if (samples == 0 || hits * 6 < samples * 5)
                throw new InvalidOperationException($"Opening unit {id} is obscured: {hits}/{samples} body samples reach the unit.");
            least = Math.Min(least, (float)hits / samples);
        }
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
        if (contoured < 10 || terrainFaceHits == 0)
            throw new InvalidOperationException("C01 needs actual river-bank contour and cliff face picking, not just a material overlay.");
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
        if (projection.BridgeSpans.Count != 4)
            throw new InvalidOperationException("Every actual C01 bridge needs an open span.");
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
            if (roles[source.Y*width+source.X]!="outside" || Neighbors(source).Any(next=>Height(next)<Height(source)
                && (!Water(next) || !spills.Contains((source,next)))))
                throw new InvalidOperationException($"C01 headwater at {source} drains across a dry or unregistered edge.");
        }
        var underpasses = projection.BridgeSpans.SelectMany(span=>Enumerable.Range(span.Start.X,span.Length)
            .Select(x=>(Cell:new Coord(x,span.Start.Y),span.WaterElevation))).ToDictionary(item=>item.Cell,item=>item.WaterElevation);
        int? WaterLevel(Coord cell) => Water(cell) ? Height(cell)
            : underpasses.TryGetValue(cell,out var level) ? level : null;
        // The two valley channels must actually drain beyond the map, rather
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
        foreach (var (from, to) in new[] { (new Coord(22, 7), new Coord(22, 9)),
            (new Coord(23, 13), new Coord(28, 13)), (new Coord(3, 12), new Coord(3, 14)) })
        {
            var cells = Enumerable.Range(0, Math.Abs(to.X - from.X) + Math.Abs(to.Y - from.Y) + 1)
                .Select(step => new Coord(from.X + step * Math.Sign(to.X - from.X),
                    from.Y + step * Math.Sign(to.Y - from.Y))).ToArray();
            if (!cells.All(IsVisibleRoad) || cells.Zip(cells.Skip(1)).Any(pair => projection.IsCliffEdge(pair.First, pair.Second)))
                throw new InvalidOperationException($"C01 mountain road {from} -> {to} must be a continuous path on the actual terrain.");
        }
        GD.Print("PIXEL_MOUNTAIN_ROADS_OK three formerly disconnected paving groups have continuous paths.");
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

    private static void CheckSceneryContacts(BoardView board, AuthoredScene scene, TacticalBattlefield battlefield, AssetCatalog assets, JsonObject authoredLevel)
    {
        var map = battlefield.Map;
        var art = PresentationJson.Load<PixelGroundDocument>(scene.PixelGroundPath!);
        var width = map["width"]!.GetValue<int>();
        var roles = map["tiles"]!.AsArray().Select(tile => art.Role(tile!.GetValue<string>())).ToArray();
        var trees = new HashSet<string> { "ruins-c01-pines", "ruins-c01-oak", "ruins-c01-gold-maple",
            "ruins-c01-red-maple", "ruins-c01-gold-aspen", "ruins-c01-spring-birch" };
        var structures = new HashSet<string> { "ruins-c01-gatehouse", "ruins-c01-guardhouse", "ruins-c01-cottage",
            "ruins-c01-shelter", "ruins-c01-watchpost", "ruins-c01-ruin-wall", "ruins-c01-pillar",
            "ruins-c01-supply-cache", "ruins-c01-ruin-workbench", "ruins-c01-roadside-altar", "ruins-c01-crates", "ruins-c01-vine-wall" };
        var occupied = new HashSet<Coord>();
        var elevation = map["elevation"]!.AsArray().Select(n=>n!.GetValue<int>()).ToArray();
        var height = map["height"]!.GetValue<int>();
        string Material(int x,int y) => x<0 || y<0 || x>=width || y>=height ? "outside"
            : art.MaterialRole(roles[y*width+x],x,y);
        var traversed = new[] { "c01-steady-victory", "c01-rush-victory", "c01-lower-victory" }
            .SelectMany(file=>PresentationJson.Load<JsonObject>($"res://tests/native/{file}.json")["actions"]!.AsArray().OfType<JsonObject>())
            .Where(order=>order["path"] is JsonArray).SelectMany(order=>order["path"]!.AsArray().OfType<JsonObject>())
            .Select(TacticalQueries.Position).ToHashSet();
        var groundStops = Enumerable.Range(0,height).SelectMany(y=>Enumerable.Range(0,width).Select(x=>new Coord(x,y)))
            .Where(cell=>battlefield.Cell(cell).Admits("foot") || battlefield.Cell(cell).Admits("mounted")).Select(cell=> (Cell:cell,
                Contact:board.Projection.LogicalCellContact(cell),Height:battlefield.Cell(cell).Elevation)).ToArray();
        var unsupported = new HashSet<string>();
        var intrusions = new List<string>();
        var foundationSamples = 0;
        var contacts = 0;
        for (var index = 0; index < scene.Placements.Count; index++)
        {
            var placement = scene.Placements[index];
            var id = placement.Id ?? throw new InvalidOperationException("C01 scenery must have an authored asset.");
            var contact = new Vector2((float)placement.X, (float)placement.Y + 1) * BoardProjection.TileSize;
            var x = (int)(contact.X / BoardProjection.TileSize);
            var y = (int)(contact.Y / BoardProjection.TileSize);
            var role = Material(x,y);
            var waterOnly=id is "ruins-c01-lilies" or "ruins-c01-water-rock";
            var wetEdge=id is "ruins-c01-reeds" or "ruins-c01-cattails";
            var stone=id is "ruins-c01-boulders" or "ruins-c01-cliff-rock" or "ruins-c01-spires";
            var wetBank=role is "plain" or "forest" && new[]{Material(x-1,y),Material(x+1,y),Material(x,y-1),Material(x,y+1)}.Contains("water");
            var compatible=waterOnly ? role=="water" : wetEdge ? role=="water" || wetBank
                : stone ? role is not ("outside" or "bridge") : role is not ("outside" or "water" or "bridge");
            if (!compatible || structures.Contains(id) && id != "ruins-c01-gatehouse" && role != "wall"
                || role=="road" && id!="ruins-c01-gatehouse")
                throw new InvalidOperationException($"C01 scenery '{id}' has an incompatible material contact at {x},{y}: {role}.");
            if ((trees.Contains(id) || stone || structures.Contains(id) && id!="ruins-c01-gatehouse")
                && traversed.Contains(new Coord(x,y)))
                throw new InvalidOperationException($"C01 solid scenery '{id}' occupies a recorded travel cell at {x},{y}.");
            if (structures.Contains(id) && !occupied.Add(new Coord(x,y)))
                throw new InvalidOperationException($"C01 fixed scenery '{id}' shares a foundation cell at {x},{y}.");
            var sprite = board.GetNode<Sprite2D>($"AuthoredScene/AuthoredStanding/Placement_{index}");
            if (!sprite.Position.IsEqualApprox(board.Projection.Project(contact)))
                throw new InvalidOperationException($"C01 scenery '{id}' has detached from the projected terrain.");
            if (structures.Contains(id) || trees.Contains(id) || stone || id == "ruins-c01-fallen-log")
            {
                // The standing anchor alone cannot detect a foundation overhanging
                // the river. Sample the central lower opaque silhouette of the
                // actual sprite at its registered elevation, not its roof bounds.
                using var image = sprite.Texture.GetImage();
                var rect = sprite.GetRect();
                var level = board.Projection.SurfaceHeight(contact,sprite.Position)/board.Projection.ElevationStep;
                var samples = new List<Vector2> { contact };
                var openGate = id=="ruins-c01-gatehouse";
                var gateSupports = new int[2];
                for (var sx=(int)(image.GetWidth()*.15);sx<(int)(image.GetWidth()*.85);sx+=2)
                    for (var sy=image.GetHeight()-1;sy>=0;sy--)
                    {
                        var sampleX=sprite.FlipH?image.GetWidth()-1-sx:sx;
                        if (image.GetPixel(sampleX,sy).A<.6f) continue;
                        // The bottom visible arch lintel over an open passage is
                        // not a foundation. Both actual pier feet must be supported.
                        if (openGate && sy<image.GetHeight()*.8f) break;
                        // A leaf cluster is not a root. Only the physical lower footprint
                        // can block a standing cell; the separate actor probe checks visual occlusion.
                        if (trees.Contains(id) && sy<image.GetHeight()*.80f) break;
                        var projected=sprite.Position+(rect.Position+new Vector2(sx,sy))*sprite.Scale;
                        var logical=board.Projection.LogicalGroundPoint(projected+Vector2.Down*level*board.Projection.ElevationStep);
                        var bx=(int)MathF.Floor(logical.X/BoardProjection.TileSize);
                        var by=(int)MathF.Floor(logical.Y/BoardProjection.TileSize);
                        if (structures.Contains(id) && (bx<0||by<0||bx>=width||by>=height
                            || art.MaterialRole(roles[by*width+bx],bx,by) is "water" or "outside" or "bridge"
                            || Math.Abs(elevation[by*width+bx]-level)>.3f))
                            unsupported.Add($"{id} at {x},{y} overhangs {bx},{by}");
                        if (openGate)
                        {
                            if (battlefield.Cell(new Coord(bx,by)).Admits("foot") || battlefield.Cell(new Coord(bx,by)).Admits("mounted"))
                                throw new InvalidOperationException($"Gate pier occupies a legal ground-unit cell at {bx},{by}.");
                            gateSupports[sx<image.GetWidth()/2?0:1]++;
                        }
                        if (structures.Contains(id)) foundationSamples++;
                        samples.Add(logical);
                        break;
                    }
                if (openGate)
                {
                    if (gateSupports.Any(count=>count==0))
                        throw new InvalidOperationException("An open gate must have two supported pier feet.");
                    CheckGatePassage(sprite, assets, battlefield, new Coord(x,y), authoredLevel);
                }
                else
                {
                    var conflicts = groundStops.Where(stop=>Math.Abs(stop.Height-level)<.3
                        && samples.Any(sample=>sample.DistanceTo(stop.Contact)<BoardProjection.TileSize*.23f))
                        .Select(stop=>stop.Cell).ToArray();
                    if (conflicts.Length > 0)
                        intrusions.Add($"{id}/{index} ({placement.X},{placement.Y}) at {string.Join(", ",conflicts)}");
                }
            }
            contacts++;
        }
        if (unsupported.Count != 0 || intrusions.Count != 0)
            throw new InvalidOperationException($"C01 standing contacts invalid. Foundations: {string.Join("; ", unsupported)}. Intrusions: {string.Join("; ", intrusions)}.");
        GD.Print($"PIXEL_SCENERY_CONTACT_OK {contacts} actual scene contacts; {foundationSamples} sampled foundation pixels; {groundStops.Length} foot/mounted-admitting cell centers clear");
    }

    private static void CheckGatePassage(Sprite2D gate, AssetCatalog assets, TacticalBattlefield battlefield, Coord center, JsonObject authoredLevel)
    {
        // This opening is a hilltop checkpoint, not a residential cul-de-sac.
        // Its gate, open court and objective belong to one continuous road axis
        // in the actual tactical map, including the descent to the public square.
        var objective = authoredLevel["scenario"]!["zones"]!.AsArray().OfType<JsonObject>()
            .Single(zone=>zone["id"]!.GetValue<string>()=="central-village")["cells"]!.AsArray().OfType<JsonObject>()
            .Select(TacticalQueries.Position).Single();
        if (objective.X != center.X || objective.Y <= center.Y)
            throw new InvalidOperationException("The gate must face the central court.");
        var axis = Enumerable.Range(center.Y-1,objective.Y-center.Y+2).Select(y=>new Coord(center.X,y)).ToArray();
        foreach (var movement in new[] { "foot", "mounted" })
        {
            if (axis.Any(cell=>!battlefield.Cell(cell).Admits(movement))
                || axis.Zip(axis.Skip(1)).Any(edge=>battlefield.TraversalCost(edge.First,edge.Second,movement) is null))
                throw new InvalidOperationException("The gate must connect to the entire accessible courtyard and central objective.");
        }
        using var architecture = gate.Texture.GetImage();
        // Use actual named runtime actor silhouettes at their registered scales:
        // an aperture that is visually too small cannot be fixed by rule exceptions.
        foreach (var (type,key) in new[] { ("c01.swordsman","campaign-torren"), ("c01.roderick","roderick-reserve") })
        {
            var unit = assets.CreateSprite(assets.ResolveUnit(type,key));
            try
            {
                using var actor = unit.Texture.GetImage();
                var actorRect = unit.GetRect();
                var gateRect = gate.GetRect();
                foreach (var direction in new[] { 1f,-1f })
                    for (var y=0;y<actor.GetHeight();y++)
                        for (var x=0;x<actor.GetWidth();x++)
                        {
                            if (actor.GetPixel(x,y).A<.6f) continue;
                            var offset=(actorRect.Position+new Vector2(x,y))*unit.Scale;
                            offset.X*=direction;
                            var at=offset/gate.Scale-gateRect.Position;
                            var gx=(int)Mathf.Round(at.X); var gy=(int)Mathf.Round(at.Y);
                            if (gx<0 || gy<0 || gx>=architecture.GetWidth() || gy>=architecture.GetHeight()
                                || architecture.GetPixel(gx,gy).A>=.6f)
                                throw new InvalidOperationException($"Actual gate opening cannot accommodate {key} at native art scale.");
                        }
            }
            finally { unit.Free(); }
        }
        GD.Print("PIXEL_GATE_PASSAGE_OK two canonical supports; continuous gate-to-court axis; foot and mounted silhouettes");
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

    private static void CheckScenicWaterBanks(BoardProjection projection, PixelGroundView view, JsonObject map, string artPath)
    {
        var art = PresentationJson.Load<PixelGroundDocument>(artPath);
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
        if (!joined)
            throw new InvalidOperationException("C01 scenic river continuation is missing its shoreline dressing.");
        GD.Print("PIXEL_SCENIC_WATER_BANK_OK");
    }
}
