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
                CheckScenicWaterBanks(board.Projection, view, state["map"]!.AsObject(), scene.PixelGroundPath!);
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
