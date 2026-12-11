#nullable enable
using System;
using Empire.Presentation.Tactical;
using System.Linq;
using System.Text.Json.Nodes;
using Godot;
using Empire.Core.Engine;

namespace Empire.Presentation;

/// <summary>Executable native-resource checks; run only through the dedicated test scene.</summary>
public partial class PresentationChecks : Node
{
    private readonly Control viewportFeedback = new()
    {
        Size = new Vector2(1180, 812),
        MouseFilter = Control.MouseFilterEnum.Ignore
    };
    public override async void _Ready()
    {
        AddChild(viewportFeedback);
        try
        {
            CheckCoveredTerrainActors();
            await CheckIdleOcclusionCache();
            CheckPaintedGround();
            Check();
            CheckCartoonActionProfiles();
            TerrainChecks.Run(this);
            GD.Print("Presentation resource contracts passed.");
            GetTree().Quit();
        }
        catch (Exception error)
        {
            GD.PushError(error.ToString());
            GetTree().Quit(1);
        }
    }

    private void CheckCartoonActionProfiles()
    {
        var scene = AuthoredScene.Load("res://data/scenes/c01-01.json");
        var catalog = AssetCatalog.Load(actorArtPath: scene.ActorArtPath);
        var level = BattleTextChecks.OpeningLevel();
        var engine = new BattleEngine(PresentationJson.Load<JsonArray>("res://data/content-packs.json"));
        var roster = engine.CreateState(level)["units"]!.AsArray().OfType<JsonObject>().ToArray();
        var sheets = new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal);
        foreach (var unit in roster)
        {
            var type = unit["type"]!.GetValue<string>();
            var key = unit["key"]!.GetValue<string>();
            var body = catalog.ResolveUnit(type, key);
            Require(body.FrameCount == 12 && body.FrameRegions?.Count == 12 && body.FrameAnchors?.Count == 12,
                "Every deployed C01 unit must have an independently authored, ground-registered twelve-pose body.");
            sheets.Add(body.ResourcePath);
            var attack = catalog.ResolveUnitClip(type, "attack", ActorClipUnit.Milliseconds, key);
            var release = attack.RequireRelease();
            Require(attack.Asset.FrameOrder[attack.FrameAt(release)] == "attack-release"
                && attack.FrameAt(release - .01) != attack.FrameAt(release),
                "Illustrated C01 action release must enter its actual release pose at the clip's own event time.");
            var walk = catalog.ResolveUnitClip(type, "move", ActorClipUnit.Cells, key);
            Require(walk.Length == 1 && walk.FrameIndices.Distinct().Count() == 4,
                "A C01 walk cycle uses distinct illustrated poses over one travelled cell.");
            var death = catalog.ResolveUnitClip(type, "death", ActorClipUnit.Milliseconds, key);
            Require(death.RequireDeath().Mode == ActorDeathMode.AfterClip
                && death.Asset.FrameOrder[death.FrameAt(death.Length)] == "fallen",
                "C01 defeat must reach its illustrated terminal body before fading.");
            foreach (var action in new[] { "idle", "hit", "celebrate" })
                Require(catalog.ResolveUnitClip(type, action, ActorClipUnit.Milliseconds, key).FrameIndices.Distinct().Count() > 1,
                    "C01 action portraits must represent independently illustrated poses.");
        }
        var knight = catalog.ResolveUnit("c01.knight", "field-knight");
        var guard = catalog.ResolveUnit("c01.legion-shield", "camp-guard");
        var genericRoderick = catalog.ResolveUnit("c01.roderick");
        var roderick = catalog.ResolveUnit("c01.roderick", "roderick-reserve");
        Require(knight.ResourcePath == guard.ResourcePath && guard.ResourcePath == genericRoderick.ResourcePath
            && knight.TopicId != guard.TopicId && guard.TopicId != genericRoderick.TopicId
            && ReferenceEquals(knight.FrameAnchors, guard.FrameAnchors)
            && ReferenceEquals(guard.FrameAnchors, genericRoderick.FrameAnchors),
            "Shared generic knight artwork must retain distinct unit topics and one pose geometry.");
        Require(roderick.ResourcePath != genericRoderick.ResourcePath && roderick.TopicId == genericRoderick.TopicId
            && roderick.FrameCount == 12 && roderick.FrameAnchors?.Count == 12
            && !ReferenceEquals(roderick.FrameAnchors,genericRoderick.FrameAnchors),
            "The named mounted reserve uses its own authored body without changing its unit topic.");
        GD.Print($"C01 illustrated action release and pose contracts passed: {roster.Length} deployed actors, {sheets.Count} distinct sheets.");
    }

    private void CheckCoveredTerrainActors()
    {
        var level = PresentationJson.Load<JsonArray>("res://data/grayflag-campaign-levels.json")
            .OfType<JsonObject>().Single(value => value["id"]!.GetValue<string>() == "c01-10");
        var engine = new BattleEngine(PresentationJson.Load<JsonArray>("res://data/content-packs.json"));
        var state = engine.CreateState(level);
        var scene = AuthoredScene.Load("res://tests/native/c10-occlusion-scene.json");
        var rendering = BoardSceneRendering.Load(scene, level, state["map"]!.AsObject());
        var board = new BoardView { AnimationsEnabled = false };
        AddChild(board);
        try
        {
            board.Configure(new(AssetCatalog.Load(), EnvironmentCatalog.Load(), engine.Grids.Get("square4"), engine.Catalog, rendering.Plane), level, scene);
            board.ConfigureGround(rendering.Ground);
            var before = state.ToJsonString();
            board.RenderState(state);
            Require(!board.Diagnostics.Any(issue => issue.StartsWith("No unobstructed occlusion cue position", StringComparison.Ordinal)),
                "C10 must find safe positions for all covered render-visible actors, not silently omit distant placements.");
            foreach (var key in new[] { "campaign-laiya", "campaign-torren", "campaign-tasha", "campaign-ivra", "old-banner-cleric", "old-banner-guard" })
            {
                var unit = state["units"]!.AsArray().OfType<JsonObject>().Single(value => value["key"]!.GetValue<string>() == key);
                var id = unit["id"]!.GetValue<int>();
                var cue = board.GetNodeOrNull<Polygon2D>($"CanonicalProjection/OccludedUnitCues/UnitCue_{id}");
                Require(cue is not null && cue.IsVisibleInTree(), $"C10 terrain-covered {key} must retain a visible independent cue.");
                var cell = new BoardCell(unit["x"]!.GetValue<int>(), unit["y"]!.GetValue<int>());
                Require(board.Pick(board.ToLocal(cue!.ToGlobal(Vector2.Zero))) == TacticalHit.Unit(cell, id),
                    $"C10 {key} cue must identify its exact unit, without changing terrain hit semantics.");
            }
            var placements = board.GetNode<Node2D>("CanonicalProjection/OccludedUnitCues").GetChildren()
                .OfType<Polygon2D>().Select(cue => (cue.Name, cue.Position)).ToArray();
            var timings = new double[3];
            for (var repeat = 0; repeat < timings.Length; repeat++)
            {
                var watch = System.Diagnostics.Stopwatch.StartNew();
                board.RenderState(state);
                timings[repeat] = watch.Elapsed.TotalMilliseconds;
                Require(board.GetNode<Node2D>("CanonicalProjection/OccludedUnitCues").GetChildren()
                    .OfType<Polygon2D>().Select(cue => (cue.Name, cue.Position)).SequenceEqual(placements),
                    "C10 identical snapshots must rebuild the same cue identities and positions.");
            }
            GD.Print(FormattableString.Invariant($"C10 full-board warm rebuild observations: {string.Join(", ", timings.Select(value => value.ToString("F2", System.Globalization.CultureInfo.InvariantCulture)))} ms; includes scenery and actors, not an isolated cue or frame-time benchmark."));
            Require(state.ToJsonString() == before, "Terrain occlusion cues must not mutate canonical battle state.");
        }
        finally { board.Free(); }
    }

    private static void CheckPaintedGround()
    {
        var packs = PresentationJson.Load<JsonArray>("res://data/content-packs.json");
        packs.Add(PresentationJson.Load<JsonObject>("res://data/samples/painted-pass-content.json"));
        var engine = new BattleEngine(packs);
        var level = PresentationJson.Load<JsonObject>("res://data/samples/painted-pass-level.json");
        var state = engine.CreateState(level);
        var map = state["map"]!.AsObject();
        var art = PresentationJson.Load<PaintedGroundDocument>("res://data/samples/painted-pass-art.json");
        var grid = engine.Grids.Get("square4");
        var tiles = map["tiles"]!.AsArray().Select(value => value!.GetValue<string>()).ToArray();
        var playable = Enumerable.Range(0, tiles.Length).Where(index => !engine.Catalog.Definition("terrains", tiles[index])!.Value.GetProperty("tags")
                .EnumerateArray().Any(tag => tag.GetString() == "outside"))
            .Select(index => new Empire.Core.Geometry.Coord(index % 16, index / 16)).ToHashSet();
        var projection = new BoardProjection(grid, art.CreatePlane, map, playable);
        foreach (var cell in playable)
            Require(projection.Pick(projection.CellCenter(cell))?.Cell == cell,
                "Every painted ground center must invert through the same registered surface.");
        var outside = new Empire.Core.Geometry.Coord(0, 0);
        Require(projection.Pick(projection.CellCenter(outside)) is null, "Painted distant scenery must not become interactive ground.");
        var movement = new Empire.Core.Tactics.MovementRules(new(engine.Catalog, engine.Grids));
        Require(movement.Battlefield(state).TraversalCost(new(7, 1), new(8, 1), "foot") is null,
            "The registered central rock must be blocked by the composed domain terrain.");
        var borrowed = ResourceLoader.Load<Texture2D>(art.ResourcePath);
        var view = PaintedGroundView.Create(art, borrowed, map, engine.Catalog);
        var authored = new Node2D();
        view.ConfigureAuthoredGround(authored);
        view.Render(projection, tiles, new int[tiles.Length], new(16, 8));
        view.ApplyDrawOrder();
        var sprite = view.GetNode<Sprite2D>("EnvironmentPainting");
        Require(sprite.Scale.X == sprite.Scale.Y && sprite.Texture.GetSize() == new Vector2(1672, 941),
            "The environment painting must retain its original aspect ratio, independently of grid registration.");
        var changed = (string[])tiles.Clone();
        changed[0] = "plain";
        Throws<InvalidOperationException>(() => view.Render(projection, changed, new int[tiles.Length], new(16, 8)),
            "A fixed painting must not silently accept changed canonical terrain.");
        var elevated = new int[tiles.Length];
        elevated[17] = 1;
        Throws<InvalidOperationException>(() => view.Render(projection, tiles, elevated, new(16, 8)),
            "Unregistered elevation must fail, not distort the painted valley.");
        view.Free();
        Require(!GodotObject.IsInstanceValid(authored) && GodotObject.IsInstanceValid(borrowed),
            "Ground teardown owns its nodes but must preserve the borrowed resource texture.");
    }

    private static void CheckBodyPicking(BoardView board, JsonObject state, int villageIndex)
    {
        var unit = board.GetNode<Node2D>("CanonicalProjection/Unit_2");
        var sprite = unit.GetNode<Sprite2D>("AuthoredSprite");
        var expected = new Empire.Core.Geometry.Coord(10, 15);
        var bodyHit = false;
        for (var y = -35; y < -8 && !bodyHit; y++)
            for (var x = -18; x <= 18 && !bodyHit; x++)
            {
                var point = unit.Position + new Vector2(x, y);
                if (sprite.IsPixelOpaque(sprite.ToLocal(board.ToGlobal(point))) && board.Pick(point) is { Kind: TacticalHitKind.Unit, UnitId: 2 } hit && hit.Cell == new BoardCell(expected.X, expected.Y))
                    bodyHit = true;
            }
        Require(bodyHit, "An opaque visible unit body must select its canonical cell above its ground footprint.");
        var occupied = state.DeepClone().AsObject();
        var width = state["map"]!["width"]!.GetValue<int>();
        var cell = new Empire.Core.Geometry.Coord(villageIndex % width, villageIndex / width);
        var moved = occupied["units"]!.AsArray().OfType<JsonObject>().Single(value => value["id"]!.GetValue<int>() == 2);
        moved["x"] = cell.X;
        moved["y"] = cell.Y;
        board.RenderState(occupied);
        unit = board.GetNode<Node2D>("CanonicalProjection/Unit_2");
        sprite = unit.GetNode<Sprite2D>("AuthoredSprite");
        var house = board.GetNode<Node2D>($"CanonicalProjection/MapStructure_{villageIndex}");
        var houseSprite = house.GetNode<Sprite2D>("AuthoredSprite");
        Require(house.ZIndex > unit.ZIndex, "Fixture must put the house foundation in front of its occupant.");
        var overlap = false;
        for (var y = -35; y < 0; y++)
            for (var x = -18; x <= 18; x++)
            {
                var point = unit.Position + new Vector2(x, y);
                var global = board.ToGlobal(point);
                if (!sprite.IsPixelOpaque(sprite.ToLocal(global)) || !houseSprite.IsPixelOpaque(houseSprite.ToLocal(global)))
                    continue;
                overlap = true;
                Require(board.Pick(point) is { Kind: TacticalHitKind.Object, UnitId: null } hit
                    && hit.Cell == new BoardCell(cell.X, cell.Y), "Opaque foreground architecture must select the object, never its hidden same-cell occupant.");
            }
        Require(overlap, "The occlusion regression must exercise actual overlapping opaque pixels.");
        board.RenderState(state);
    }

    private static void CheckMotherRootArt(AssetCatalog assets)
    {
        foreach (var (state, expectedIndex, frame) in new[]
        {
            (StructureVisualState.Normal, 0, "normal"),
            (StructureVisualState.Captured, 0, "normal"),
            (StructureVisualState.Damaged, 1, "damaged"),
            (StructureVisualState.Disabled, 1, "damaged"),
            (StructureVisualState.Destroyed, 2, "destroyed")
        })
        {
            var art = assets.ResolveStructure("c01.mother-root", state)
                ?? throw new InvalidOperationException("The protected mother root requires authored lifecycle art.");
            var index = AssetCatalog.FrameIndex(art.Asset, art.Frame);
            var expectedRegion = new Rect2(expectedIndex * 724, 0, 724, 724);
            Require(art.Frame == frame && art.Depth == BoardDepthLayer.Standing
                && art.Asset.ResourcePath == "res://assets/native/c15-silverwood-v1/mother-root.png"
                && index == expectedIndex && art.Asset.RegionAt(index) == expectedRegion
                && art.Asset.AnchorAt(index).IsEqualApprox(new Vector2(362, 582)),
                "Mother-root lifecycle uses its three hand-painted states and shared authored ground contact, not a generic tree or gray fallback.");
            var sprite = assets.CreateSprite(art.Asset, art.Frame);
            try
            {
                Require(sprite.Texture is AtlasTexture texture && texture.Region == expectedRegion
                    && sprite.Scale.IsEqualApprox(new Vector2(.08f, .08f))
                    && SpriteGroundContact.Offset(sprite).IsEqualApprox(Vector2.Zero),
                    "Mother-root atlas regions preserve logical scale and ground registration across lifecycle states.");
            }
            finally { sprite.Free(); }
        }
    }

    private void Check()
    {
        CheckDepthBands();
        ActorFrameRegionChecks.Run();
        var assets = AssetCatalog.Load();
        CheckMotherRootArt(assets);
        var bindings = PresentationJson.Load<ArtBindings>("res://data/art-bindings.json");
        foreach (var (unitType, binding) in bindings.Units)
        {
            var asset = assets.ResolveUnit(unitType);
            Require(asset.TopicId == binding.TopicId, $"Declared unit art keeps its canonical identity: {unitType}.");
            for (var index = 0; index < asset.FrameCount; index++)
            {
                var frame = assets.CreateFrameTexture(asset, index);
                Require(frame.Atlas.ResourcePath == asset.ResourcePath && frame.Region == asset.RegionAt(index)
                    && frame.GetSize() == asset.RegionAt(index).Size,
                    $"Every declared unit and animation frame resolves to an actual selected native resource: {unitType}/{index}.");
            }
        }
        var generic = assets.ResolveUnit("c01.swordsman");
        var torren = assets.ResolveUnit("c01.swordsman", "campaign-torren");
        Require(torren.Identity == "torren-stage01", "Actor key must select Torren's own declared sheet.");
        Require(torren.TopicId == generic.TopicId && torren.Footprint == generic.Footprint,
            "Named sheet must preserve canonical identity/footprint.");
        Require(torren.FrameWidth != generic.FrameWidth, "Fixture must exercise independent actor canvas width.");
        Throws<InvalidOperationException>(() => assets.ResolveUnit("c01.archer", "campaign-torren"),
            "Mismatched actor type must be rejected.");

        var unitSprite = assets.CreateSprite(torren);
        try
        {
            var frame = unitSprite.Texture as AtlasTexture
                ?? throw new InvalidOperationException("Sprite must use a native AtlasTexture.");
            Require(frame.Region.Size.IsEqualApprox(torren.RegionAt(0).Size),
                "Atlas frame must be measured in physical pixels.");
            Require((unitSprite.Offset * unitSprite.Scale).IsEqualApprox(-torren.Anchor * torren.PresentationScale),
                "Logical anchor must be preserved through density scaling.");
            Require(unitSprite.Modulate == Colors.White, "Actor pixels must not receive a team recolor.");
            Require((unitSprite.Texture.GetSize() * unitSprite.Scale).IsEqualApprox(
                torren.RegionAt(0).Size / torren.PixelDensity * torren.PresentationScale),
                "Density must not double the visual canvas.");
        }
        finally { unitSprite.Free(); }
        Require(AssetCatalog.FrameIndex(torren, "walk-b") == 3
            && AssetCatalog.FrameIndex(torren, "attack") == 2,
            "Animation roles must use declared ordering.");
        var attack = assets.CreateFrameTexture(torren, AssetCatalog.FrameIndex(torren, "attack"));
        Require(attack.Region == torren.RegionAt(AssetCatalog.FrameIndex(torren, "attack")),
            "Attack frame must crop the correct atlas region.");
        Throws<InvalidOperationException>(() => AssetCatalog.FrameIndex(torren, "nonexistent"),
            "Undeclared animation role must not fall back to idle.");
        const string missingPath = "res://assets/not-exported-contract-check.png";
        try
        {
            assets.CreateFrameTexture(torren with
            {
                ResourcePath = missingPath
            }, 0);
            throw new InvalidOperationException("Missing physical art must not produce a placeholder texture.");
        }
        catch (MissingArtResourceException error)
        {
            Require(error.Resource == missingPath, "Missing resource diagnostics must retain the exact path.");
        }

        var environment = EnvironmentCatalog.Load();
        var house = assets.ResolveMapStructure("village");
        var houseSprite = assets.CreateSprite(house, "normal");
        try
        {
            Require(SpriteGroundContact.Offset(houseSprite).IsEqualApprox(
                (house.GroundFront - house.Anchor) * house.PresentationScale),
                "Foreground depth contact must be distinct from the house placement anchor.");
            Require(SpriteGroundContact.Offset(houseSprite).Y > 8,
                "House foundation must sort after its threshold, not be clipped by flat ground.");
        }
        finally { houseSprite.Free(); }
        var fence = environment.ResolveCell("farm-fence-straight");
        var fenceSprite = environment.CreateSprite(fence.Id, 0.75f, true);
        try
        {
            var expected = new Vector2(fence.CellWidth - fence.GroundFront.X, fence.GroundFront.Y)
                - fence.Anchor;
            Require(SpriteGroundContact.Offset(fenceSprite).IsEqualApprox(expected * fence.PresentationScale * 0.75f),
                "Reflected fence foreground contact must use frame-local reflection and placement scale exactly once.");
        }
        finally { fenceSprite.Free(); }
        // This block checks the legacy 2D sprite compositor, not current miniature C01.
        var scene = HistoricalPaintedC01Fixture.Scene;
        var placement = environment.ResolveCell("temperate-hill-cap");
        var propSprite = environment.CreateSprite(placement.Id, 0.82f, true);
        try
        {
            Require(propSprite.FlipH, "Environment flip must remain frame-local.");
            Require((propSprite.Offset * propSprite.Scale).IsEqualApprox(
                -placement.Anchor * placement.PresentationScale * 0.82f),
                "Authored environment scale must be applied exactly once.");
        }
        finally { propSprite.Free(); }

        var level = HistoricalPaintedC01Fixture.Level;
        var engine = new BattleEngine(PresentationJson.Load<JsonArray>("res://data/content-packs.json"));
        var state = engine.CreateBattle(level).Snapshot();
        var before = state.ToJsonString();
        var board = new BoardView();
        AddChild(board);
        board.Configure(new(assets, environment, engine.Grids.Get("square4"), engine.Catalog, BoardPlane.Dimetric), level, scene);
        board.RenderState(state);
        Require(state.ToJsonString() == before, "Rendering must not mutate canonical state.");
        Require(board.RenderedUnitCount == board.ProjectionUnitCount && board.ProjectionUnitCount == 19,
            "All GrayFlag actors must resolve to real resources.");
        Require(board.RenderedAuthoredPlacementCount == scene.Placements.Count + scene.FramePlacements.Count,
            "Every authored placement must resolve to a real resource.");
        var distantFrame = board.GetNode<Node2D>("AuthoredScene/DistantFrame");
        Require(distantFrame.GetChildCount() == scene.FramePlacements.Count(placement => placement.Layer == "distant"),
            "Distant foliage must use the single authored placement list.");
        Require(distantFrame.ZIndex < board.Projection.DepthPatches.Min(patch =>
                board.Projection.LayerAtDepth(patch.Depth, BoardDepthLayer.Surface)),
            "Distant foliage must remain behind every playable surface.");
        foreach (var sprite in distantFrame.GetChildren().OfType<Sprite2D>())
        {
            Require(sprite.GetChildCount() == 0, "Distant foliage must not cast a playable-ground shadow.");
            Require(sprite.Modulate.R < 0.4f && sprite.Modulate.G < 0.4f && sprite.Modulate.B < 0.4f,
                "Distant foliage must remain visually subordinate to tactical subjects.");
        }
        Require(!board.Diagnostics.Any(message => message.Contains("Missing", StringComparison.Ordinal)
            || message.Contains("not included", StringComparison.Ordinal)),
            "The current fixture must not silently omit selected art.");
        var unit = board.GetNode<Node2D>("CanonicalProjection/Unit_2");
        Require(unit.GetMeta("actor_key").AsString() == "campaign-torren",
            "Canonical actor key must survive projection.");
        Require(unit.Position.IsEqualApprox(board.Projection.CellContact(new Empire.Core.Geometry.Coord(10, 15))),
            "Actor contact must sample the shared terrain surface at the canonical cell center.");
        Require(!board.SurfaceReady,
            "Incomplete compositor must never be described as the complete scene.");
        var villageIndex = Enumerable.Range(0, state["map"]!["tiles"]!.AsArray().Count)
            .First(index => state["map"]!["tiles"]![index]!.GetValue<string>() == "village");
        CheckBodyPicking(board, state, villageIndex);
        var ownedVillage = state.DeepClone().AsObject();
        ownedVillage["map"]!["owners"]![villageIndex] = 1;
        board.RenderState(ownedVillage);
        var village = board.GetNode<Node2D>($"CanonicalProjection/MapStructure_{villageIndex}");
        Require(village.HasNode("OwnerBanner"), "Canonical ownership must produce its separate map banner.");
        Require(((AtlasTexture)village.GetNode<Sprite2D>("AuthoredSprite").Texture).Region.Position == Vector2.Zero,
            "Ownership must not demand a duplicated captured building frame.");
        board.RenderState(state);
        var captureTransition = new BattlePresentationTransition(1,
            Empire.Core.Determinism.EcmaJson.ToElement(state),
            Empire.Core.Determinism.EcmaJson.ToElement(new JsonObject { ["kind"] = "capture" }),
            new[] { Empire.Core.Determinism.EcmaJson.ToElement(new JsonObject { ["type"] = "capture", ["captured"] = true }) },
            Empire.Core.Determinism.EcmaJson.ToElement(ownedVillage), false);
        var capturePlayback = board.PresentTransitionAsync(viewportFeedback, captureTransition);
        Require(capturePlayback.IsCompletedSuccessfully && capturePlayback.Result,
            "Capture playback must update the owner banner without requesting a baked owner frame.");
        Require(board.GetNode<Node2D>($"CanonicalProjection/MapStructure_{villageIndex}").HasNode("OwnerBanner"),
            "Capture playback must preserve the declared structure image and show canonical ownership.");
        board.RenderState(state);
        Require(board.GetChildCount() == 2, "Repeated projection must not duplicate visual layers.");
        var stableSurface = board.Projection;
        var changed = (JsonObject)state.DeepClone();
        changed["units"]!.AsArray()[1]!["x"] = 6;
        changed["units"]!.AsArray()[1]!["hp"] = 98.0d;
        changed["units"]!.AsArray()[1]!["facing"] = "south";
        board.RenderState(changed);
        Require(board.GetNode<Sprite2D>("CanonicalProjection/Unit_2/AuthoredSprite").Scale.X < 0,
            "Settled south-facing actors must preserve the projected down-left direction after movement.");
        Require(ReferenceEquals(stableSurface, board.Projection), "Unit-only changes must retain the terrain projection and viewport cache.");
        Require(board.GetNode<Node2D>("CanonicalProjection/Unit_2").Position.IsEqualApprox(
            board.Projection.CellContact(new(6, changed["units"]!.AsArray()[1]!["y"]!.GetValue<int>()))),
            "New canonical position must replace, not append to, the old projection.");
        Require(state.ToJsonString() == before, "Rendering another projection must leave the original intact.");
        changed["units"]!.AsArray()[1]!["key"] = null;
        changed["units"]!.AsArray()[1]!["type"] = "not-exported-unit";
        board.RenderState(changed);
        Require(board.RenderedUnitCount == 18 && board.ProjectionUnitCount == 19
            && board.Diagnostics.Any(message => message.Contains("not-exported-unit", StringComparison.Ordinal))
            && board.RenderingIssueCount > 0,
            "Unavailable art must be explicitly diagnosed without substituting another actor.");
        board.Configure(new(assets, environment, engine.Grids.Get("square4"), engine.Catalog, BoardPlane.Dimetric), level, scene);
        board.RenderState(state);
        Require(board.GetChildCount() == 2, "Repeated configuration must not duplicate scene layers.");
        board.Configure(new(assets, environment, engine.Grids.Get("square4"), engine.Catalog, BoardPlane.Dimetric),
            MaterialSceneFixtureChecks.Level, MaterialSceneFixtureChecks.Scene);
        CheckTerrain(board, engine.CreateState(MaterialSceneFixtureChecks.Level));
        board.QueueFree();
    }

    private static void CheckDepthBands()
    {
        var projection = TerrainChecks.FlatProjection(["plain"], [0], new Vector2I(1, 1));
        Require(projection.FacingVector("south").X < 0 && projection.FacingVector("south").Y > 0
            && projection.FacingVector("east").X > 0 && projection.FacingVector("east").Y > 0,
            "Grid directions must use the same dimetric basis as movement and attack contacts.");
        Require(projection.LogicalCellContact(new(0, 0)) == new Vector2(16, 16)
            && projection.CellContact(new(0, 0)) == projection.CellCenter(new(0, 0)),
            "Native cell-bound physical contact is the grid center, never its south edge.");
        projection.PrepareDepthPartitions([20f], Array.Empty<float>());
        var source = projection.Triangles.Single(triangle => triangle.LogicalB.Y == 32 && triangle.LogicalC.Y == 32);
        var patches = projection.DepthPatches.Where(patch => patch.Source == source).ToArray();
        var area = 0f;
        foreach (var patch in patches)
        {
            var partition = projection.DepthPartitions.Single(value => value.StartDepth == patch.Depth);
            foreach (var vertex in patch.Vertices)
            {
                Require(projection.Depth(vertex.Logical) >= patch.Depth - 0.0001f && projection.Depth(vertex.Logical) <= partition.EndDepthExclusive + 0.0001f,
                    "A ground partition must not paint across a required contact boundary.");
                Require(vertex.Projected.IsEqualApprox(source.ProjectedA * vertex.SourceWeights.X
                    + source.ProjectedB * vertex.SourceWeights.Y + source.ProjectedC * vertex.SourceWeights.Z),
                    "Depth bands must interpolate the original surface, not invent another projection.");
            }
            for (var index = 1; index + 1 < patch.Vertices.Count; index++)
                area += Math.Abs((patch.Vertices[index].Logical - patch.Vertices[0].Logical)
                    .Cross(patch.Vertices[index + 1].Logical - patch.Vertices[0].Logical)) / 2;
            var groundDepth = projection.LayerAtDepth(patch.Depth, BoardDepthLayer.Surface);
            var actorDepth = projection.LayerAtDepth(20, BoardDepthLayer.Standing);
            Require(patch.Depth <= 20 ? groundDepth < actorDepth : groundDepth > actorDepth,
                "Ground behind a contact must stay behind; genuine foreground ground must still occlude.");
        }
        Require(Mathf.IsEqualApprox(area, 256), "Depth clipping must preserve the full source triangle area.");
        projection.PrepareDepthPartitions([20f], Array.Empty<float>());
        Require(projection.DepthPartitions.All(partition => !(partition.StartDepth < 21 && partition.EndDepthExclusive > 21)),
            "No combined terrain partition may cross a standing foreground boundary.");
        var cliffMap = JsonNode.Parse("""
            {"width":1,"height":2,"tiles":["plain","plain"],"elevation":[1,0],
             "cliffs":[{"from":{"x":0,"y":0},"to":{"x":0,"y":1}}]}
            """)!.AsObject();
        var cliff = new BoardProjection(new Empire.Core.Geometry.Square4Grid(), BoardPlane.Dimetric, cliffMap,
            new System.Collections.Generic.HashSet<Empire.Core.Geometry.Coord> { new(0, 0), new(0, 1) });
        Require(cliff.Faces.Count > 0, "An actual canonical cliff must expose its camera-facing connection.");
        foreach (var face in cliff.Faces)
            Require(cliff.Pick((face.ProjectedA + face.ProjectedB + face.ProjectedC + face.ProjectedD) / 4)?.Cell is null,
                "A visible cliff face must not pick a hidden top cell behind it.");
    }

    private static void CheckTerrain(BoardView board, JsonObject state)
    {
        var width = state["map"]!["width"]!.GetValue<int>();
        var height = state["map"]!["height"]!.GetValue<int>();
        var materials = WorldMaterialsManifest.Load();
        Require(Enumerable.Range(0, 256).Select(TerrainView.CanonicalBlobMask).Distinct().Count() == 47,
            "Canonical diagonal suppression must produce exactly Blob47.");
        board.ConfigureGround(TerrainView.Factory(materials));
        board.RenderState(state);
        var terrain = board.GetNode<TerrainView>("AuthoredScene/Terrain");
        Require(terrain.RenderedSceneryCount > 0, "Terrain must use deterministic resource-backed scenery.");
        Require(!terrain.Diagnostics.Any(message => message.Contains("Missing", StringComparison.Ordinal)),
            string.Join("\n", terrain.Diagnostics));
        Require(board.SurfaceReady,
            "Player-facing status must retain scene warnings without developer acceptance prose.");
        Require(board.Diagnostics.Any(message => message.Contains("runtimeReady=false", StringComparison.Ordinal))
            && board.RenderingIssueCount == board.Diagnostics.Count(message => !message.Contains("runtimeReady=false", StringComparison.Ordinal)),
            "Source art-review metadata must remain in diagnostics without leaking into player-facing status.");
        var ground = terrain.GetNode<Node2D>("ComposedTerrain/ProjectedGround/LogicalGround/ComposedTerrain/Ground");
        var field = ground.GetNode<Sprite2D>("WorldField");
        using var fieldMask = field.Texture.GetImage();
        var tiles = state["map"]!["tiles"]!.AsArray();
        for (var index = 0; index < tiles.Count; index++)
            Require((fieldMask.GetPixel(index % width * 64 + 32, index / width * 64 + 32).A > .99)
                == (tiles[index]!.GetValue<string>() != "c01.outside"),
                "Field coverage must derive from canonical playable cells, not a second outline.");
        var road = ground.GetNode<Sprite2D>("RoadCorridor");
        using var roadMask = road.Texture.GetImage();
        Require(roadMask.GetWidth() == width * 64 && roadMask.GetHeight() == height * 64,
            "Road technical mask must preserve the logical map extent at density two.");
        for (var index = 0; index < tiles.Count; index++)
        {
            if (tiles[index]!.GetValue<string>() != "road")
                continue;
            Require(roadMask.GetPixel(index % width * 64 + 32, index / width * 64 + 32).A > 0.99,
                $"Road center must have actual native coverage at {index % width},{index / width}.");
        }
        var forest = ground.GetNode<Sprite2D>("ForestFloor");
        using var forestMask = forest.Texture.GetImage();
        var firstForest = Enumerable.Range(0, tiles.Count).First(index => tiles[index]!.GetValue<string>() == "forest");
        Require(forestMask.GetPixel(firstForest % width * 64 + 32, firstForest / width * 64 + 32).A > .99,
            "Forest alpha must reach a canonical forest cell center.");
        var cachedLayer = terrain.GetChild(0);
        board.RenderState(state);
        Require(terrain.GetChildCount() == 1 && terrain.GetChild(0) == cachedLayer,
            "Unchanged canonical terrain must retain one native composition, not append duplicate layers.");
        var raised = state.DeepClone().AsObject();
        var elevation = raised["map"]!["elevation"]!.AsArray();
        var changedCell = Enumerable.Range(0, tiles.Count).First(index =>
            tiles[index]!.GetValue<string>() == "plain" && elevation[index]!.GetValue<int>() == 0);
        elevation[changedCell] = 1;
        var raisedBefore = raised.ToJsonString();
        board.RenderState(raised);
        Require(terrain.GetChild(0) != cachedLayer,
            "An elevation-only change must invalidate the terrain composition cache.");
        var changedCoord = new Empire.Core.Geometry.Coord(changedCell % width, changedCell / width);
        var raisedCenter = board.Projection.CellCenter(changedCoord);
        Require(board.Projection.Pick(raisedCenter)?.Cell == changedCoord,
            "Raised surface center and inverse picking must refer to the same canonical cell.");
        Require(raised.ToJsonString() == raisedBefore,
            "Height projection must never advance canonical state.");
        board.RenderState(state);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private static void Throws<T>(Action action, string message) where T : Exception
    {
        try
        {
            action();
        }
        catch (T) { return; }
        throw new InvalidOperationException(message);
    }
}
