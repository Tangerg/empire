#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using Empire.Core.Engine;
using Empire.Core.Geometry;
using Empire.Core.Tactics;
using Empire.Presentation.Tactical;
using Godot;

namespace Empire.Presentation;

/// <summary>Native resource/alpha regression checks. Test projections never dispatch battle actions.</summary>
internal static class TerrainChecks
{
    internal static AuthoredScene Scene(JsonObject level)
    {
        var id = level["id"]!.GetValue<string>();
        var path = $"res://data/scenes/{id}.json";
        return Godot.FileAccess.FileExists(path) ? AuthoredScene.Load(path) : new AuthoredScene
        {
            LevelId = id,
            MapSize = [level["width"]!.GetValue<int>(), level["height"]!.GetValue<int>()],
            RuntimeReady = false,
            Title = "No recovered authored scene; canonical terrain projection only."
        };
    }

    internal static BoardProjection FlatProjection(string[] tiles, int[] elevation, Vector2I size)
    {
        var map = new JsonObject
        {
            ["width"] = size.X,
            ["height"] = size.Y,
            ["tiles"] = new JsonArray(tiles.Select(value => (JsonNode?)JsonValue.Create(value)).ToArray()),
            ["elevation"] = new JsonArray(elevation.Select(value => (JsonNode?)JsonValue.Create(value)).ToArray()),
            ["cliffs"] = new JsonArray()
        };
        var cells = Enumerable.Range(0, tiles.Length).Select(index => new Empire.Core.Geometry.Coord(index % size.X, index / size.X)).ToHashSet();
        return new BoardProjection(new Empire.Core.Geometry.Square4Grid(), BoardPlane.Dimetric, map, cells);
    }

    internal static void Run(Node parent)
    {
        var materials = WorldMaterialsManifest.Load();
        var environment = EnvironmentCatalog.Load();
        var levels = PresentationJson.Load<JsonArray>("res://data/grayflag-campaign-levels.json");
        var engine = new BattleEngine(PresentationJson.Load<JsonArray>("res://data/content-packs.json"));
        foreach (var level in levels.OfType<JsonObject>())
        {
            var state = engine.CreateState(level);
            var unchanged = state.ToJsonString();
            var scene = AuthoredScene.Load($"res://data/scenes/{level["id"]!.GetValue<string>()}.json");
            var rendering = BoardSceneRendering.Load(scene, level, state["map"]!.AsObject());
            var board = new BoardView();
            parent.AddChild(board);
            try
            {
                board.Configure(new(AssetCatalog.Load(), environment,
                    engine.Grids.Get(level["rules"]?["grid"]?.GetValue<string>() ?? "square4"),
                    engine.Catalog, rendering.Plane), level, scene);
                board.ConfigureGround(rendering.Ground);
                board.RenderState(state);
                Require(!board.Diagnostics.Any(message => message.Contains("Missing", StringComparison.Ordinal)),
                    $"{scene.LevelId}: {string.Join("; ", board.Diagnostics)}");
                Require(state.ToJsonString() == unchanged, "Scene composition changed the canonical state.");
                Require(board.Diagnostics.Contains("Authored scene is marked runtimeReady=false in the source document.") == !scene.RuntimeReady,
                    "Scene review diagnostics must reflect the actual authored metadata.");
                if (scene.LevelId == "c01-01")
                {
                    CheckCurrentC01Crossings(engine, state);
                    CheckPixelRelief(engine, state, board.Projection);
                    Require(board.FindChildren("*", "Sprite2D", true, false).OfType<Sprite2D>().Count(sprite =>
                        sprite.HasMeta("environment_cell") && sprite.GetMeta("environment_cell").AsString()
                            .StartsWith("ruins-c01-bank-", StringComparison.Ordinal)) >= 4,
                        "C01 must render authored rock shelves along its interior streams, not merely register unused resources.");
                    Require(board.FindChildren("*", "Sprite2D", true, false).OfType<Sprite2D>().Count(sprite =>
                        sprite.HasMeta("environment_cell") && sprite.GetMeta("environment_cell").AsString()
                            .StartsWith("ruins-c01-stone-lip-", StringComparison.Ordinal)) >= 4,
                        "C01 paved terraces need visible chipped coping in the actual scene.");


                    // Landmark sprites are projections of the three real capturable cells,
                    // not decorative duplicates that advertise phantom interactions.
                    var landmarks = board.FindChildren("*", "Sprite2D", true, false).OfType<Sprite2D>()
                        .Where(sprite => sprite.HasMeta("environment_cell"))
                        .Where(sprite => sprite.GetMeta("environment_cell").AsString() is
                            "ruins-c01-capture-shrine" or "ruins-c01-supply-station").ToArray();
                    Require(landmarks.Length == 3 && landmarks.All(sprite => sprite.GetNodeOrNull<Sprite2D>("SourceStructureContact") is not null),
                        "Each canonical capturable site has a unique authored landmark and terrain contact.");
                    foreach (var (cell, art) in new[] { (new BoardCell(13, 9), "ruins-c01-capture-shrine"),
                        (new BoardCell(4, 16), "ruins-c01-supply-station"), (new BoardCell(19, 6), "ruins-c01-supply-station") })
                    {
                        var target = board.Projection.CellContact(new Coord(cell.X, cell.Y));
                        Require(landmarks.Any(sprite => sprite.GetMeta("environment_cell").AsString() == art
                            && sprite.Position.IsEqualApprox(target)), "Landmark must track its actual terrain cell.");
                    }

                    // Scenic terrain is a real visual continuation of the shared
                    // heightfield, but it never becomes a legal tactical cell.
                    var scenicCell = new Coord(33, 7);
                    var scenicPoint = board.Projection.CellContact(scenicCell);
                    Require(board.Projection.Triangles.Any(triangle => triangle.Cell == scenicCell),
                        "The outer forest participates in projected terrain.");
                    Require(board.Projection.Pick(scenicPoint)?.Cell is null,
                        "Outside scenic land remains non-interactive.");
                    var field = new TacticalBattlefield(state, engine.Catalog);
                    Require(field.TraversalCost(new Coord(29, 7), new Coord(30, 7), "foot") is null,
                        "The decorative continuation cannot become a legal walking route.");
                    // This bank cell is canonically walkable even when the illustrated rock overlaps it.
                    var bank = new BoardCell(14, 12);
                    var bankPoint = board.Projection.CellCenter(new Coord(bank.X, bank.Y));
                    var bankHit = board.Pick(bankPoint);
                    Require(bankHit == TacticalHit.Ground(bank),
                        $"C01 decorative bank scenery must not make a legal ground cell unclickable: {bankPoint} -> {bankHit}.");
                }
                GD.Print($"Authored scene projection: {scene.LevelId}, {board.ProjectionUnitCount} actors, {board.Diagnostics.Count} diagnostics.");
            }
            finally { parent.RemoveChild(board); board.Free(); }
        }
        // Keep the exact two-hill/old-ramp negative controls as historical technical
        // evidence, not requirements imposed on the rebuilt live river-valley C01.
        CheckOpeningHills(engine, engine.CreateState(HistoricalPaintedC01Fixture.Level));
        var fixture = MaterialSceneFixtureChecks.Scene;
        var fixtureState = engine.CreateState(MaterialSceneFixtureChecks.Level);
        var fixtureTiles = fixtureState["map"]!["tiles"]!.AsArray().Select(tile => tile!.GetValue<string>()).ToArray();
        var view = new TerrainView();
        parent.AddChild(view);
        try
        {
            view.Configure(new(environment, engine.Grids.Get("square4"), null), materials, fixture);
            view.Render(FlatProjection(fixtureTiles, new int[40], new(8, 5)), fixtureTiles, new int[40], new(8, 5));
            CheckRiver(view, materials, fixture, fixtureTiles, new(8, 5));
        }
        finally { parent.RemoveChild(view); view.Free(); }
        CheckOccupancy(parent, materials, environment);
        CheckCrossings(materials, environment);
        CheckRiverGeometry();
        CheckRoadShoulder();
        CheckEdgeSupport(materials);
        GD.Print("Terrain checks passed: authored scene renderers, live C01 river crossings and historical hill access/connectivity, independent material river/bridge registration, raw diagonal occupancy, river width validation and junction topology.");
    }

    private static void CheckCurrentC01Crossings(BattleEngine engine, JsonObject state)
    {
        var field = new TacticalBattlefield(state, engine.Catalog);
        var map = state["map"]!.AsObject();
        var width = map["width"]!.GetValue<int>();
        var height = map["height"]!.GetValue<int>();
        var tiles = map["tiles"]!.AsArray().Select(tile => tile!.GetValue<string>()).ToArray();
        string Terrain(int x, int y) => x >= 0 && y >= 0 && x < width && y < height ? tiles[y * width + x] : "c01.outside";
        var crossings = CrossingRenderer.Topology(width, height, (x,y) => Terrain(x,y) == "bridge",
            (x,y) => Terrain(x,y) is "plain" or "road");
        Require(crossings.Count == 4 && crossings.All(component => component.Runs.Count == 1 && component.Runs[0].Length == 2),
            "The new ravine contains four independent two-cell bridges.");
        foreach (var component in crossings)
        {
            var run = component.Runs[0];
            var dx = run.Horizontal ? 1 : 0;
            var dy = run.Horizontal ? 0 : 1;
            var first = new Coord(run.Start.X - dx, run.Start.Y - dy);
            foreach (var profile in new[] { "foot", "mounted", "heavy" })
                for (var step = 0; step <= run.Length; step++)
                {
                    var from = new Coord(first.X + step * dx, first.Y + step * dy);
                    var to = new Coord(from.X + dx, from.Y + dy);
                    Require(field.TraversalCost(from, to, profile) is > 0 && field.TraversalCost(to, from, profile) is > 0,
                        "Bridge decks connect two real navigable landings in both directions.");
                }
        }
        foreach(var (x,y) in Enumerable.Range(0,width*height).Select(i=>(i%width,i/width)))
            if(Terrain(x,y)=="water")
                foreach(var (dx,dy) in new[]{(1,0),(-1,0),(0,1),(0,-1)})
                    if(Terrain(x+dx,y+dy) is not ("water" or "c01.outside"))
                        Require(field.TraversalCost(new Coord(x+dx,y+dy),new Coord(x,y),"foot") is null,
                            "Water is not an invented alternate walking route.");
    }

    private static void CheckPixelRelief(BattleEngine engine, JsonObject state, BoardProjection projection)
    {
        var field = new TacticalBattlefield(state, engine.Catalog);
        var water = new Coord(9, 13);
        var land = new Coord(8, 13);
        var bridge = new Coord(9, 15);
        Require(field.Cell(land).Elevation == field.Cell(water).Elevation + 1
            && field.Cell(bridge).Elevation == field.Cell(land).Elevation,
            "The ravine floor is lower than the foothold and bridges connect their landings.");
        Require(field.IsCliff(land, water) && field.TraversalCost(land, water, "foot") is null,
            "A visible ravine wall is a real impassable edge.");
        Require(projection.Faces.Any(face => face.HigherCell == land && face.LowerCell == water),
            "The near-facing ravine wall projects an actual cliff face.");
        foreach (var (lower, upper) in new[]
        {
            (new Coord(6, 12), new Coord(6, 11)),
            (new Coord(12, 8), new Coord(12, 7)),
            (new Coord(18, 10), new Coord(19, 10)),
            (new Coord(12, 15), new Coord(12, 14)),
            (new Coord(22, 11), new Coord(22, 10)),
            (new Coord(24, 16), new Coord(24, 15)),
            (new Coord(28, 11), new Coord(28, 10))
        })
        {
            Require(field.Cell(upper).Elevation == field.Cell(lower).Elevation + 1
                && !field.IsCliff(lower, upper)
                && field.TraversalCost(lower, upper, "foot") is > 0
                && field.TraversalCost(upper, lower, "foot") is > 0,
                "Each authored terrace approach admits legal two-way climbing.");
            var flat = projection.FlatGroundTransform * projection.LogicalCellContact(upper);
            Require(projection.CellContact(upper).Y < flat.Y,
                "Raised tactical cells project to their true elevated contact.");
        }
    }

    internal static void CheckOpeningHills(BattleEngine engine, JsonObject state)
    {
        var movement = new MovementRules(new(engine.Catalog, engine.Grids));
        var battlefield = movement.Battlefield(state);
        var board = engine.Space.Board(state);
        var cliffs = state["map"]!["cliffs"]!.AsArray().OfType<JsonObject>().ToArray();
        Require(cliffs.Length == 21, "The two low hills must retain their finite authored rock bands.");
        var withoutCliffs = state.DeepClone().AsObject();
        withoutCliffs["map"]!["cliffs"] = new JsonArray();
        var openBattlefield = movement.Battlefield(withoutCliffs);
        foreach (var cliff in cliffs)
        {
            var upper = new Coord(cliff["from"]!["x"]!.GetValue<int>(), cliff["from"]!["y"]!.GetValue<int>());
            var lower = new Coord(cliff["to"]!["x"]!.GetValue<int>(), cliff["to"]!["y"]!.GetValue<int>());
            if (battlefield.Cell(upper).Elevation < battlefield.Cell(lower).Elevation)
                (upper, lower) = (lower, upper);
            Require(battlefield.Cell(upper).Elevation == 2 && battlefield.Cell(lower).Elevation < 2,
                "An authored low rock band must descend from a height-two platform.");
            Require(battlefield.IsCliff(upper, lower) && battlefield.IsCliff(lower, upper),
                "An authored cliff must be an undirected canonical edge.");
            Require(battlefield.TraversalCost(upper, lower, "foot") is null
                && battlefield.TraversalCost(lower, upper, "foot") is null,
                "Foot movement crossed an authored rock band.");
            Require(battlefield.TraversalCost(upper, lower, "flying") == 1
                && battlefield.TraversalCost(lower, upper, "flying") == 1,
                "Flying movement failed to cross an authored rock band.");
            Require(openBattlefield.TraversalCost(upper, lower, "foot") is > 0,
                "A cliff must block an otherwise legal descent, not merely exceed the climb limit.");
        }

        var scout = state["units"]!.AsArray().OfType<JsonObject>()
            .Single(unit => unit["key"]?.GetValue<string>() == "ridge-scout");
        var scoutBudget = movement.MovementBudget(state, scout);
        Require(TacticalQueries.Position(scout) == new Coord(13, 6), "The ridge scout must start on the rear northern platform.");
        Coord[][] ramps = [
            [new(11, 10), new(11, 9), new(11, 8)],
            [new(12, 10), new(12, 9), new(12, 8)],
            [new(13, 10), new(13, 9), new(13, 8)],
            [new(22, 22), new(23, 22), new(24, 22)],
            [new(22, 23), new(23, 23), new(24, 23)]
        ];
        var probe = state.DeepClone().AsObject();
        var probeScout = scout.DeepClone().AsObject();
        probe["units"] = new JsonArray(probeScout);
        foreach (var ramp in ramps)
        {
            for (var step = 0; step < ramp.Length; step++)
                Require(battlefield.Cell(ramp[step]).Elevation == step,
                    "Each visible main ramp must retain its continuous 0-to-1-to-2 elevation sequence.");
            for (var step = 1; step < ramp.Length; step++)
                foreach (var (from, to) in new[] { (ramp[step - 1], ramp[step]), (ramp[step], ramp[step - 1]) })
                {
                    var cost = battlefield.TraversalCost(from, to, "foot");
                    Require(cost is > 0 && cost <= scoutBudget,
                        "A main-ramp step must fit the actual starting scout's movement budget.");
                    probeScout["x"] = from.X;
                    probeScout["y"] = from.Y;
                    var field = engine.Space.ComputeMoveField(probe, probeScout);
                    var path = engine.Space.PathTo(field, probe, to);
                    Require(field.Stops.Contains(board.IndexOf(to)) && path is not null && path.SequenceEqual(new[] { from, to }),
                        "The composed movement policy must permit both directions on every visible main ramp.");
                }
        }

        var corridor = new Coord(16, 14);
        var connectivity = new Dictionary<(string MovementClass, int Budget), (HashSet<Coord> FromCorridor, HashSet<Coord> ToCorridor)>();
        foreach (var unit in state["units"]!.AsArray().OfType<JsonObject>())
        {
            var definition = engine.Catalog.Definition("units", unit["type"]!.GetValue<string>())!.Value;
            var movementClass = definition.GetProperty("movementClass").GetString()!;
            var profile = engine.Catalog.Definition("movementProfiles", movementClass)!.Value;
            if (!profile.GetProperty("tags").EnumerateArray().Any(tag => tag.GetString() == "ground"))
                continue;
            var budget = movement.MovementBudget(state, unit);
            var key = (movementClass, budget);
            if (!connectivity.TryGetValue(key, out var connected))
            {
                connected = (Connected(false), Connected(true));
                connectivity.Add(key, connected);
            }
            var origin = TacticalQueries.Position(unit);
            Require(connected.FromCorridor.Contains(origin) && connected.ToCorridor.Contains(origin),
                $"Starting unit {unit["key"]} is terrain-isolated from the central corridor within its movement budget.");

            HashSet<Coord> Connected(bool reverse)
            {
                // Topology ignores temporary unit occupancy; each edge must still fit a real turn's budget.
                var reached = new HashSet<Coord> { corridor };
                var pending = new Queue<Coord>();
                pending.Enqueue(corridor);
                while (pending.TryDequeue(out var at))
                    foreach (var next in board.Neighbours(at))
                    {
                        var cost = reverse ? battlefield.TraversalCost(next, at, movementClass)
                            : battlefield.TraversalCost(at, next, movementClass);
                        if (cost is > 0 && cost <= budget && reached.Add(next))
                            pending.Enqueue(next);
                    }
                return reached;
            }
        }
    }

    private static void CheckRiver(TerrainView view, WorldMaterialsManifest materials, AuthoredScene scene, string[] tiles, Vector2I size)
    {
        var ground = view.GetNode<Node2D>("ComposedTerrain/ProjectedGround/LogicalGround/ComposedTerrain/Ground");
        using var river = ground.GetNode<Sprite2D>("RiverWater").Texture.GetImage();
        using var bank = ground.GetNode<Sprite2D>("RiverBank").Texture.GetImage();
        using var shape = ground.GetNode<Sprite2D>("WorldField").Texture.GetImage();
        Require(river.GetWidth() == size.X * 64 && river.GetHeight() == size.Y * 64, "River mask must preserve full density-two extent.");
        var water = materials.Materials["water-material"].Replaces;
        var road = materials.Materials["road-material"].Replaces;
        bool Matches(string tile, MaterialReplacement replacement) => materials.TerrainBindings[tile].Connected is { } binding
            && binding.Atlas == replacement.Atlas && binding.Mask == replacement.Mask;
        bool Settlement(string tile) => materials.TerrainTags[tile].Intersect(materials.GroundTagFamilies["settlement"]).Any();
        RequireAlphaOnly(river, size, index => Matches(tiles[index], water), "River painted a dry canonical cell.");
        RequireAlphaOnly(bank, size, index => Matches(tiles[index], water) || tiles[index] == "plain"
            || Matches(tiles[index], road) && !Settlement(tiles[index]), "River bank painted forbidden terrain.");
        RequireAlphaOnly(shape, size, index => !materials.TerrainTags[tiles[index]].Intersect(materials.GroundTagFamilies["outside"]).Any(),
            "Playable shape painted an outside cell.");
        Require(river.GetData().Where((_, index) => index % 4 == 3).Any(alpha => alpha == 255), "Authored river has no actual opaque coverage.");
        var surface = ground.GetNode<Sprite2D>("Surface_meadow-stony");
        Require(surface.Material is ShaderMaterial clipped && clipped.GetShaderParameter("has_playable_shape").AsBool(),
            "Irregular boundary must clip hill/ground materials, not just the field underneath.");
        var bridges = view.GetNode<Node2D>("ComposedTerrain/ProjectedGround/LogicalGround/ComposedTerrain/Crossings");
        Require(bridges.GetChildCount() > 0, "The material fixture bridge must use a native source sprite.");
        foreach (var bridge in bridges.GetChildren().OfType<Sprite2D>())
        {
            if (bridge.GetMeta("axis").AsString() != "horizontal")
                continue;
            var source = materials.Crossings!.Horizontal;
            Require((bridge.Texture.GetSize() * bridge.Scale).IsEqualApprox(new Vector2((float)source.SourceSize[0], (float)source.SourceSize[1])
                * (float)source.LogicalPerSourcePixel), "Registered crossing must preserve its full original canvas, not stretch by run length.");
            Require((bridge.Offset * bridge.Scale).IsEqualApprox(-new Vector2((float)source.SourceFoot[0], (float)source.SourceFoot[1])
                * (float)source.LogicalPerSourcePixel), "Bridge registration foot changed.");
        }
        Require(scene.River?.Widths?.Distinct().Count() > 1, "The material fixture must exercise an authored narrow bridge throat.");
    }

    private static void RequireAlphaOnly(Image image, Vector2I size, Func<int, bool> allowed, string message)
    {
        image.Convert(Image.Format.Rgba8);
        var pixels = image.GetData();
        for (var y = 0; y < size.Y * 64; y++)
            for (var x = 0; x < size.X * 64; x++)
                if (!allowed(y / 64 * size.X + x / 64) && pixels[(y * size.X * 64 + x) * 4 + 3] != 0)
                    throw new InvalidOperationException($"{message} Pixel {x},{y}.");
    }

    private static void CheckOccupancy(Node parent, WorldMaterialsManifest materials, EnvironmentCatalog environment)
    {
        var replacement = materials.Materials["water-material"].Replaces;
        var waterId = materials.TerrainBindings.First(pair => pair.Value.Connected is { } connection
            && connection.Atlas == replacement.Atlas && connection.Mask == replacement.Mask).Key;
        var tiles = Enumerable.Repeat("plain", 9).ToArray();
        tiles[4] = waterId;
        tiles[2] = waterId; // NE-only neighbor: raw mask 2, deliberately not canonical Blob47 mask 0.
        var view = new TerrainView();
        parent.AddChild(view);
        try
        {
            view.Configure(new(environment, new Empire.Core.Geometry.Square4Grid(), null), materials, new AuthoredScene { LevelId = "alpha-contract", MapSize = [3, 3] });
            view.Render(FlatProjection(tiles, new int[9], new(3, 3)), tiles, new int[9], new Vector2I(3, 3));
            using var actual = view.GetNode<Sprite2D>("ComposedTerrain/ProjectedGround/LogicalGround/ComposedTerrain/Ground/AreaWater").Texture.GetImage();
            using var source = ResourceLoader.Load<Texture2D>(materials.Materials["water-material"].Occupancy!.ResourcePath).GetImage();
            if (source.IsCompressed())
                Require(source.Decompress() == Error.Ok, "Occupancy PNG decompression failed.");
            actual.Convert(Image.Format.Rgba8);
            source.Convert(Image.Format.Rgba8);
            using var center = actual.GetRegion(new Rect2I(64, 64, 64, 64));
            using var expected = source.GetRegion(new Rect2I(2 * 64, 0, 64, 64));
            Require(center.GetData().SequenceEqual(expected.GetData()), "Water must preserve all eight raw neighbor bits and original source alpha.");
            RequireAlphaOnly(actual, new Vector2I(3, 3), index => tiles[index] == waterId, "Occupancy water escaped water cells.");
        }
        finally { parent.RemoveChild(view); view.Free(); }
    }

    private static void CheckCrossings(WorldMaterialsManifest materials, EnvironmentCatalog environment)
    {
        bool Bridge(int x, int y) => (x == 2 && y >= 1 && y <= 3) || (y == 2 && x >= 1 && x <= 3);
        bool Route(int x, int y) => (x == 2 && (y == 0 || y == 4)) || (y == 2 && (x == 0 || x == 4));
        var topology = CrossingRenderer.Topology(5, 5, Bridge, Route);
        Require(topology.Count == 1 && topology[0].Runs.Count == 2 && CrossingRenderer.Junction(topology[0]) == new Vector2(80, 80),
            "Five-cell source plus crossing must have two complete runs about one common pivot.");
        var parent = new Node2D();
        try
        {
            var source = materials.Crossings!;
            var forceRegisteredStone = new CrossingManifest
            {
                Horizontal = source.Horizontal,
                Vertical = source.Vertical,
                Junction = source.Junction,
                VerticalLegacyIds = ["stone-bridge-vertical"]
            };
            var diagnostics = new List<string>();
            CrossingRenderer.Add(parent, forceRegisteredStone, environment, path => ResourceLoader.Load<Texture2D>(path), topology, diagnostics);
            Require(diagnostics.Count == 0 && parent.GetChildCount() == 1 && parent.GetChild(0).GetChildCount() == 2,
                "Registered plus crossing must compose its two original sources with no resource fallback.");
            foreach (var sprite in parent.GetChild(0).GetChildren().OfType<Sprite2D>())
                Require(sprite.Material is ShaderMaterial shader && shader.GetShaderParameter("first_cut").VariantType == Variant.Type.Vector4,
                    "Each plus crossing axis needs its source-local alpha openings.");
        }
        finally { parent.Free(); }
    }

    private static void CheckEdgeSupport(WorldMaterialsManifest materials)
    {
        var asset = (materials.EdgeDecorations ?? throw new InvalidOperationException("Edge decoration dependency absent.")).Assets.First();
        var placement = new EdgeDecorationPlacement
        {
            Id = "supported-edge",
            AssetId = asset.Id,
            Center = [48, 48],
            Scale = .02,
            FlipX = true,
            TerrainSupport = new() { Origin = [0, 0], Rows = [["plain", "plain", "plain"], ["plain", "plain", "plain"], ["plain", "plain", "plain"]] }
        };
        var scene = new EdgeDecorationScene { LevelId = "edge-contract", MapSize = [3, 3], Placements = [placement] };
        var manifest = new EdgeDecorationManifest { SchemaVersion = 1, MeaningfulAlphaMin = 2, Assets = [asset], Scenes = [scene] };
        EdgeDecorationRenderer.Validate(manifest);
        var tiles = Enumerable.Repeat("not-the-authored-terrain", 9).ToArray();
        var root = new Node2D();
        try
        {
            var requested = false;
            var count = EdgeDecorationRenderer.Add(root, manifest, scene.LevelId, new Vector2I(3, 3), tiles,
                path => { requested = true; return ResourceLoader.Load<Texture2D>(path); }, new List<string>());
            Require(count == 0 && !requested, "Changed local terrain must disable authored overlays before loading art.");
            for (var y = 0; y < placement.TerrainSupport.Rows.Length; y++)
                for (var x = 0; x < placement.TerrainSupport.Rows[y].Length; x++)
                    tiles[(placement.TerrainSupport.Origin[1] + y) * 3 + placement.TerrainSupport.Origin[0] + x] = placement.TerrainSupport.Rows[y][x];
            count = EdgeDecorationRenderer.Add(root, manifest, scene.LevelId, new Vector2I(3, 3), tiles,
                path => ResourceLoader.Load<Texture2D>(path), new List<string>());
            Require(count > 0 && root.HasNode(placement.Id), "An exactly supported source overlay must render.");
            var sprite = root.GetNode<Sprite2D>(placement.Id);
            var sign = new Vector2(placement.FlipX ? -1 : 1, placement.FlipY ? -1 : 1);
            var anchor = (RasterResources.Pair(asset.SourceAnchor, asset.Id) + Vector2.One * asset.SourcePadding)
                * (float)(asset.LogicalPerSourcePixel * placement.Scale);
            Require((sprite.Offset * sprite.Scale).IsEqualApprox(-anchor * sign),
                "Source padding/anchor and transform-local flips must survive native registration.");
        }
        finally { root.Free(); }
    }

    private static void CheckRiverGeometry()
    {
        var profile = new RiverProfile { Width = 48, BankWidth = 58, Knots = [[1.5, 0], [1.5, 2]], Widths = [48, 24] };
        using var mask = WaterMasks.River(3, 2, profile, (_, _) => true, (_, _) => true, false);
        Require(mask.GetPixel(96, 64).A > .99f && mask.GetPixel(0, 64).A == 0, "Authored variable river ribbon lost its center/edge.");
        try
        {
            WaterMasks.ValidateRiver(new RiverProfile { Width = 48, BankWidth = 58, Knots = [[1, 1], [1, 0]] });
            throw new InvalidOperationException("Upstream/reversed river knots were accepted.");
        }
        catch (InvalidOperationException error) when (error.Message.StartsWith("River requires", StringComparison.Ordinal)) { }
    }

    private static void CheckRoadShoulder()
    {
        bool Road(int x, int y) => y == 1 && x >= 1 && x <= 5 || x == 5 && y == 2;
        bool Connected(int x, int y) => Road(x, y) || x == 0 && y == 1;
        var profile = new RoadCorridorProfile { Width = 20, MaxTangentCut = 16, MaxPlainOverhang = 0, ProtectedCells = [[0, 1]] };
        using var mask = RoadCorridorMask.Create(7, 4, profile, Road, Connected, (_, _) => true);
        using var repeated = RoadCorridorMask.Create(7, 4, profile, Road, Connected, (_, _) => true);
        Require(mask.GetData().SequenceEqual(repeated.GetData()), "Road shoulder must be stable across identical projections.");
        RequireAlphaOnly(mask, new Vector2I(7, 4), index => Road(index % 7, index / 7),
            "Zero-overhang road shoulder escaped its canonical cells.");
        for (var x = 1; x <= 5; x++)
            Require(mask.GetPixel(x * 64 + 32, 96).A > .99f, "Road softening removed a connected center, including its corner.");
        Require(mask.GetPixel(352, 160).A > .99f, "Road softening removed the endpoint center.");
        Require(Enumerable.Range(76, 10).Count(y => mask.GetPixel(160, y).A is > .02f and < .98f) >= 4,
            "Road shoulder must feather inward across several pixels, not remain a hard raster edge.");
        Require(Math.Abs(mask.GetPixel(128, 78).A - mask.GetPixel(256, 78).A) > .05f,
            "Straight road shoulder should have modest coherent width variation rather than uniform tape edges.");
    }

    private static void Require(bool value, string message)
    {
        if (!value)
            throw new InvalidOperationException(message);
    }
}
