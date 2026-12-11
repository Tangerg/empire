using System.Text.Json.Nodes;
using Empire.Application;
using Empire.Core.Engine;
using Empire.Core.Geometry;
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
            board.Configure(new(AssetCatalog.Load(actorArtPath: scene.ActorArtPath), EnvironmentCatalog.Load(),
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
                CheckScenicWaterBanks(board.Projection, view, state["map"]!.AsObject(), scene.PixelGroundPath!);
                CheckShoreCorners(state["map"]!.AsObject(), scene.PixelGroundPath!);
                CheckSceneryContacts(board, scene, state["map"]!.AsObject());
                CheckBridgeApproaches(state["map"]!.AsObject(), scene.PixelGroundPath!);
            }
            else if (PresentationJson.Load<PixelGroundDocument>(scene.PixelGroundPath!).OrganicShoreWidth is not null)
                throw new InvalidOperationException("Only the C01 artist profile opts into the rounded land contact.");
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

    private static void CheckSceneryContacts(BoardView board, AuthoredScene scene, JsonObject map)
    {
        var art = PresentationJson.Load<PixelGroundDocument>(scene.PixelGroundPath!);
        var width = map["width"]!.GetValue<int>();
        var roles = map["tiles"]!.AsArray().Select(tile => art.Role(tile!.GetValue<string>())).ToArray();
        var trees = new HashSet<string> { "ruins-c01-pines", "ruins-c01-oak", "ruins-c01-gold-maple",
            "ruins-c01-red-maple", "ruins-c01-gold-aspen", "ruins-c01-spring-birch" };
        var contacts = 0;
        for (var index = 0; index < scene.Placements.Count; index++)
        {
            var placement = scene.Placements[index];
            if (placement.Id is not { } id || !trees.Contains(id) && id != "ruins-c01-shelter") continue;
            var contact = new Vector2((float)placement.X, (float)placement.Y + 1) * BoardProjection.TileSize;
            var x = (int)(contact.X / BoardProjection.TileSize);
            var y = (int)(contact.Y / BoardProjection.TileSize);
            var role = art.MaterialRole(roles[y * width + x], x, y);
            if (trees.Contains(id) && role is "water" or "outside" || id == "ruins-c01-shelter" && role != "wall")
                throw new InvalidOperationException($"C01 scenery '{id}' has an incompatible material contact at {x},{y}: {role}.");
            var sprite = board.GetNode<Sprite2D>($"AuthoredScene/AuthoredStanding/Placement_{index}");
            if (!sprite.Position.IsEqualApprox(board.Projection.Project(contact)))
                throw new InvalidOperationException($"C01 scenery '{id}' has detached from the projected terrain.");
            contacts++;
        }
        GD.Print($"PIXEL_SCENERY_CONTACT_OK {contacts} actual trees and shelter contacts");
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
