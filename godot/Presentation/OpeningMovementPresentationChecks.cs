using System.Text.Json.Nodes;
using Empire.Application;
using Empire.Core.Determinism;
using Empire.Localization;
using Empire.Presentation.Tactical;
using Godot;

namespace Empire.Presentation;

/// <summary>Exercises the real tactical screen and its authored movement playback, then undoes the receipt.</summary>
public partial class OpeningMovementPresentationChecks : Node
{
    public override async void _Ready()
    {
        try
        {
            foreach (var id in new[] { "candidate-02", "candidate-03" })
                await Check(id);
            GetTree().Quit(0);
        }
        catch (Exception error)
        {
            GD.PushError(error.ToString());
            GetTree().Quit(1);
        }
    }

    private async Task Check(string candidate)
    {
        var opening = CampaignOpeningContent.Load(candidate);
        var (engine, level, _) = opening;
        var presentation = opening.Presentation(GodotTextCatalog.LoadSimplifiedChinese());
        var session = new GrayFlagSession(new(engine, presentation, new JsonArray()), level);
        var scene = AuthoredScene.Load($"res://data/scenes/{level["id"]!.GetValue<string>()}.json");
        var rendering = BoardSceneRendering.Load(scene, level, engine.CreateState(level)["map"]!.AsObject());
        var screen = new BattleScreen();
        AddChild(screen);
        try
        {
            screen.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            screen.BindSession(new(presentation.Messages, presentation.Battle, PortraitCatalogResources.Load(), session,
                new(AssetCatalog.Load(actorArtPath: scene.ActorArtPath), EnvironmentCatalog.Load(), engine.Grids.Get("square4"), engine.Catalog, rendering.Plane)), level, scene);
            screen.ConfigureGround(rendering.Ground);
            screen.ConfigureDynamicState();
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            var queries = session.GetTacticalQueries(1);
            var actor = queries.Unit(queries.Actors().First())!;
            var target = queries.MoveStops(actor.Id).Where(at => at != actor.At && queries.UnitAt(at) is null)
                .OrderByDescending(at => Math.Abs(at.X-actor.At.X)+Math.Abs(at.Y-actor.At.Y)).First();
            var before = EcmaJson.Stringify(session.Snapshot());
            screen.SelectHit(TacticalHit.Unit(actor.At, actor.Id));
            screen.SelectHit(TacticalHit.Ground(target));
            if (screen.Selection is not { Kind: TacticalSelectionKind.Destination } selected || selected.Destination != target)
                throw new InvalidOperationException($"No destination preview: {candidate}/{target}.");
            using (var input = new InputEventKey { Keycode = Key.W, PhysicalKeycode = Key.W, Pressed = true })
                GetViewport().PushInput(input, true);
            using (var input = new InputEventKey { Keycode = Key.W, PhysicalKeycode = Key.W, Pressed = false })
                GetViewport().PushInput(input, true);
            if (session.Revision != 1 || session.ActionLog.Single()["command"]!["ability"]!.GetValue<string>() != "wait")
                throw new InvalidOperationException($"No committed move-and-wait: {candidate}.");
            var sawPlayback = screen.IsPresenting;
            for (var i = 0; i < 600 && screen.IsPresenting; i++)
            {
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                sawPlayback = true;
            }
            var moved = session.Snapshot()["units"]!.AsArray().OfType<JsonObject>().Single(u => u["id"]!.GetValue<int>() == actor.Id);
            if (!sawPlayback || screen.IsPresenting || moved["x"]!.GetValue<int>() != target.X || moved["y"]!.GetValue<int>() != target.Y
                || screen.Board.RenderingIssueCount != 0)
                throw new InvalidOperationException($"Movement presentation did not settle at the canonical destination: {candidate}.");
            var undo = screen.FindChild("Undo", true, false) as Button;
            if (undo is null || undo.Disabled)
                throw new InvalidOperationException($"Undo unavailable after legal movement: {candidate}.");
            undo.EmitSignal(Button.SignalName.Pressed);
            for (var i = 0; i < 20 && session.Revision != 2; i++)
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            if (session.Revision != 2 || EcmaJson.Stringify(session.Snapshot()) != before)
                throw new InvalidOperationException($"Undo failed to restore the opening state: {candidate}.");
            GD.Print($"OPENING_MOVE_PRESENTATION_OK {candidate} {actor.At}->{target}; playback settled; undo restored");
        }
        finally
        {
            screen.QueueFree();
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        }
    }
}
