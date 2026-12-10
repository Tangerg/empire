using System.Text.Json.Nodes;
using Empire.Application;
using Empire.Core.Geometry;
using Godot;

namespace Empire.Presentation;

/// <summary>Each thematic opening must compose in isolation and commit a real legal move.</summary>
public partial class CampaignOpeningChecks : Node
{
    public override void _Ready()
    {
        try
        {
            foreach (var id in new[] { "candidate-02", "candidate-03" })
            {
                var opening = CampaignOpeningContent.Load(id);
                var (engine, level, _) = opening;
                var presentation = opening.Presentation(Empire.Localization.GodotTextCatalog.LoadSimplifiedChinese());
                var session = new GrayFlagSession(new(engine, presentation, new JsonArray()), level);
                _ = session.ProjectHud(new(1, session.Revision), new(), null, null, false);
                var battle = engine.CreateBattle(level);
                var state = battle.Snapshot();
                if (state["phase"]!.GetValue<string>() != "playing" || state["units"]!.AsArray().Count != level["units"]!.AsArray().Count)
                    throw new InvalidOperationException($"{id} must begin an active battle with the authored roster.");
                var hero = state["units"]!.AsArray().OfType<JsonObject>().First(unit => unit["owner"]!.GetValue<int>() == 1);
                var field = engine.Space.ComputeMoveField(state, hero);
                var next = field.Tiles.Values.First(tile => tile.Free && tile.Cost > 0);
                var path = engine.Space.PathTo(field, state, new Coord(next.X, next.Y))
                    ?? throw new InvalidOperationException($"{id} cannot move its opening hero.");
                var before = battle.StateHash;
                battle.Dispatch(new JsonObject
                {
                    ["kind"] = "command", ["unit"] = hero["id"]!.DeepClone(),
                    ["path"] = new JsonArray(path.Select(cell => new JsonObject { ["x"] = cell.X, ["y"] = cell.Y }).ToArray()),
                    ["command"] = new JsonObject { ["ability"] = "wait" }
                });
                if (before == battle.StateHash)
                    throw new InvalidOperationException($"{id} did not commit a real battle transition.");
                GD.Print($"OPENING_OK {id} {level["id"]} {level["width"]}x{level["height"]} {battle.StateHash}");
            }
            GetTree().Quit(0);
        }
        catch (Exception error)
        {
            GD.PushError(error.ToString());
            GetTree().Quit(1);
        }
    }
}
