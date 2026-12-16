#nullable enable
using System;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Godot;
using Empire.Application;
using Empire.Presentation.Tactical;

namespace Empire.Presentation;

public partial class NativeCapture
{
    private async Task CaptureLiveC01Victory(GrayFlagGame game)
    {
        var battle = FindBattleScreen(game) ?? throw new InvalidOperationException("Missing C01 battle after normal entry.");
        var viewport = GetViewport();
        var orders = PresentationJson.Load<JsonObject>("res://tests/native/c01-lower-victory.json")["actions"]!.AsArray();
        if (OS.GetCmdlineUserArgs().Contains("--c01-live-light-ferry"))
            C01MissionChecks.UseAnsweringFerryRoute(orders);
        if (OS.GetCmdlineUserArgs().Contains("--capture-c01-healing"))
        {
            if (!OS.GetCmdlineUserArgs().Contains("--c01-live-light-ferry"))
                throw new InvalidOperationException("The healing capture requires the ferry witness route.");
            orders.Insert(53, JsonNode.Parse("""
                {"kind":"command","unit":4,"path":[{"x":9,"y":10},{"x":10,"y":10},{"x":11,"y":10},{"x":11,"y":9}],
                "command":{"ability":"heal","target":{"x":12,"y":9}}}
                """)!);
        }
        var useCpu = false;
        await CapturePlate("battle-opening");
        for (var index = 0; index < orders.Count; index++)
        {
            var order = orders[index]!.AsObject();
            var kind = order["kind"]!.GetValue<string>();
            if (useCpu)
            {
                if (kind == "endTurn") useCpu = false;
                continue;
            }
            await WaitReady(false);
            var before = battle.DisplayedRevision ?? throw new InvalidOperationException("No live revision.");
            try
            {
                if (kind == "endTurn")
                {
                    await PressOpeningButton(game, "EndTurn");
                    useCpu = true;
                }
                else if (kind == "tactic")
                {
                    var key = $"tactics/{order["commander"]!.GetValue<string>()}:{order["tactic"]!.GetValue<string>()}";
                    await PressOrder(key);
                    await Aim(Cell(order["target"]!));
                }
                else if (kind == "command")
                {
                    var unit = order["unit"]!.GetValue<int>();
                    var path = order["path"]!.AsArray().Select(value => Cell(value!)).ToArray();
                    await PressOpeningButton(game, "PartyUnit_" + unit);
                    viewport.GuiReleaseFocus();
                    for (var i = 1; i < path.Length; i++)
                        await PressReviewKey(Direction(path[i-1], path[i]));
                    await PressReviewKey(Key.Enter);
                    if (battle.Selection is not { Kind: TacticalSelectionKind.Destination } destination
                        || destination.UnitId != unit || !destination.Path.SequenceEqual(path))
                        throw new InvalidOperationException($"Could not compose exact route {string.Join(",",path)}; live {string.Join(",",battle.Selection?.Path ?? [])}.");
                    var command = order["command"]!.AsObject();
                    var ability = command["ability"]!.GetValue<string>();
                    if (ability == "attack")
                    {
                        var weapon = command["weapon"]!.GetValue<string>();
                        var commands = battle.GetNode<TacticalHud>("TacticalHud").Projection!.Sections.Single(x => x.Key == "commands");
                        var entry = commands.Rows.Single(x => x.Icon == "weapon:" + weapon);
                        await PressOrder("commands/" + entry.Key);
                        if (battle.Selection?.Weapon == weapon)
                        {
                            if (index == 17 || index == 29) await CapturePlate("first-combat-choice");
                            if (index == 31 && OS.GetCmdlineUserArgs().Contains("--check-c01-single-target-attack"))
                            {
                                var target = Cell(command["target"]!);
                                if (battle.DisplayedRevision != before || battle.Selection.TargetSubjects.Count != 1
                                    || battle.Selection.PreviewTarget?.Cell != target)
                                    throw new InvalidOperationException("A single-target attack must preview without acting.");
                                if (OS.GetCmdlineUserArgs().Contains("--check-c01-recovery-readout"))
                                {
                                    var previewHud = battle.GetNode<TacticalHud>("TacticalHud");
                                    var self = previewHud.FindChild("attacker", true, false) as Control;
                                    var other = previewHud.FindChild("recipient", true, false) as Control;
                                    var noRetaliation = Empire.Localization.GodotTextCatalog.LoadSimplifiedChinese()
                                        .Format("ui.hud.exchange.no_retaliation");
                                    if (self?.FindChild("ImpactCaption", true, false) is not Label caption
                                        || caption.Text != noRetaliation
                                        || self.FindChild("ImpactValue", true, false) is not null
                                        || self.FindChild("HealthTrack", true, false) is not Control ownTrack
                                        || other?.FindChild("HealthTrack", true, false) is not Control otherTrack
                                        || !Mathf.IsEqualApprox(ownTrack.GetGlobalRect().Position.Y, otherTrack.GetGlobalRect().Position.Y))
                                        throw new InvalidOperationException("Without a counter, both HP tracks must still line up and no damage value can appear for the attacker.");
                                    GD.Print("C01_NO_COUNTER_TRACKS_ALIGNED");
                                }
                                await CapturePlate("single-target-preview");
                                await PressReviewKey(Key.Escape);
                                if (battle.DisplayedRevision != before || battle.Selection.Kind != TacticalSelectionKind.Destination)
                                    throw new InvalidOperationException("Cancel must preserve the order preview and battle revision.");
                                await CapturePlate("single-target-canceled");
                                await PressOrder("commands/" + entry.Key);
                                if (battle.DisplayedRevision != before || battle.Selection.PreviewTarget?.Cell != target)
                                    throw new InvalidOperationException("Rearming should show the same target and no damage yet.");
                                var sampleHit = OS.GetCmdlineUserArgs().Contains("--capture-c01-impact");
                                var automatic = battle.Board.AdvanceAnimationsAutomatically;
                                if (sampleHit) battle.Board.AdvanceAnimationsAutomatically = false;
                                try
                                {
                                    await PressOrder("target/confirm-preview");
                                    if (sampleHit)
                                    {
                                        var activeFrames = 0;
                                        for (var frame = 0; frame < 140 && battle.Board.IsPresenting; frame++)
                                        {
                                            battle.Board.AdvancePresentation(.025);
                                            if (battle.Board.FindChild("Hit", true, false) is Node2D hit
                                                && hit.GetNodeOrNull<Label>("Number") is { } number
                                                && ++activeFrames is 1 or 5 or 12)
                                            {
                                                GD.Print($"C01_HIT_SAMPLE frame={activeFrames} damage={number.Text} pos={number.GlobalPosition}");
                                                await CapturePlate($"hit-{activeFrames:D2}");
                                            }
                                            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                                        }
                                        if (activeFrames < 5)
                                            throw new InvalidOperationException("Could not sample the real displayed hit through recovery.");
                                    }
                                }
                                finally { battle.Board.AdvanceAnimationsAutomatically = automatic; }
                                await WaitReady(false);
                                if (battle.DisplayedRevision != before + 1)
                                    throw new InvalidOperationException("The visible Confirm must commit exactly one attack.");
                                await CapturePlate("single-target-confirmed");
                                GD.Print("C01_SINGLE_TARGET_PREVIEW_CANCEL_CONFIRM_OK");
                            }
                            else await Aim(Cell(command["target"]!));
                        }
                        else if (battle.DisplayedRevision <= before || index == 31 &&
                            OS.GetCmdlineUserArgs().Contains("--check-c01-single-target-attack"))
                            throw new InvalidOperationException("The actual order did not present the required choice: " + weapon);
                    }
                    else if (ability == "heal")
                    {
                        await CapturePlate("heal-preview");
                        var automatic = battle.Board.AdvanceAnimationsAutomatically;
                        battle.Board.AdvanceAnimationsAutomatically = false;
                        try
                        {
                            await PressOrder("commands/heal");
                            if (battle.DisplayedRevision != before || battle.Selection?.PreviewTarget?.Cell != Cell(command["target"]!))
                                throw new InvalidOperationException("Choosing the single legal healing recipient must not commit it.");
                            var healingHud = battle.GetNode<TacticalHud>("TacticalHud");
                            var estimate = healingHud.Projection!.Sections.Single(section => section.Key == "forecast")
                                .Rows.Single(row => row.Key == "heal-preview");
                            if (estimate.Gauge is null) throw new InvalidOperationException("Healing preview must give projected HP.");
                            GD.Print($"C01_HEAL_FORECAST {estimate.Label}");
                            if (OS.GetCmdlineUserArgs().Contains("--check-c01-recovery-readout"))
                            {
                                var plate = healingHud.FindChild("forecastPlate", true, false) as Control;
                                if (estimate.Gauge is not { Before: 92, Value: 112, Maximum: 112 }
                                    || plate is null || plate.Size.X > 355
                                    || plate.FindChild("ImpactValue", true, false) is not Label { Text: "+20" }
                                    || plate.FindChild("HealthBefore", true, false) is not Label { Text: "92" }
                                    || plate.FindChild("HealthAfter", true, false) is not Label { Text: "112" }
                                    || plate.FindChild("ForecastGain", true, false) is not Control gain
                                    || plate.FindChild("ForecastRemaining", true, false) is not Control hp
                                    || !Mathf.IsEqualApprox(gain.AnchorLeft, 92f / 112f) || gain.AnchorRight != 1
                                    || !Mathf.IsEqualApprox(hp.AnchorRight, gain.AnchorLeft) || gain.Size.X < 12)
                                    throw new InvalidOperationException("The native compact healing forecast must show exactly the projected gain and old health, without committing.");
                                GD.Print("C01_RECOVERY_DELTA_AND_COMPACT_PREVIEW_OK");
                            }
                            await CapturePlate("heal-planned");
                            await PressReviewKey(Key.Escape);
                            if (battle.DisplayedRevision != before || battle.Selection?.Kind != TacticalSelectionKind.Destination)
                                throw new InvalidOperationException("Canceling heal must keep the destination without spending the action.");
                            await PressOrder("commands/heal");
                            await PressOrder("target/confirm-preview");
                            var activeFrames = 0;
                            for (var frame = 0; frame < 160 && battle.Board.IsPresenting; frame++)
                            {
                                battle.Board.AdvancePresentation(.025);
                                if (battle.Board.FindChild("Heal", true, false) is Node2D heal
                                    && heal.GetNodeOrNull<Label>("Number") is { } number && ++activeFrames is 1 or 7)
                                {
                                    if (!number.Text.StartsWith("+", StringComparison.Ordinal) || number.Text == "+0")
                                        throw new InvalidOperationException("The heal must show an actual positive amount.");
                                    var pixels = number.GetGlobalTransformWithCanvas().X.Length();
                                    if (!Mathf.IsEqualApprox(pixels, 1))
                                        throw new InvalidOperationException($"Healing glyphs must be screen-sized, got scale {pixels}.");
                                    GD.Print($"C01_HEAL_FRAME amount={number.Text} screen-scale={pixels}");
                                    await CapturePlate($"heal-{activeFrames:D2}");
                                }
                                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                            }
                            if (activeFrames < 7) throw new InvalidOperationException("The healing animation did not resolve.");
                        }
                        finally { battle.Board.AdvanceAnimationsAutomatically = automatic; }
                    }
                    else if (ability is "wait" or "capture")
                        await PressReviewKey(ability == "wait" ? Key.W : Key.C);
                    else throw new InvalidOperationException("Unsupported player order " + ability);
                    if (path.Last() == new BoardCell(11,15) && unit == 3)
                    {
                        await WaitReady(false);
                        await CapturePlate("ferry-answered");
                    }
                }
                else throw new InvalidOperationException("Unsupported route entry " + kind);
                await WaitReady(true);
                if (FindBattleScreen(game) != battle)
                {
                    GD.Print($"C01_LIVE_CONCLUDED step={index} revisionBefore={before}");
                    break;
                }
                if (battle.DisplayedRevision <= before)
                    throw new InvalidOperationException("Actual order didn't advance battle.");
                GD.Print($"C01_LIVE_ORDER_OK {index}:{kind} revision={battle.DisplayedRevision}");
            }
            catch (Exception error)
            {
                throw new InvalidOperationException($"C01 actual inputs stopped at entry {index}: {order.ToJsonString()}", error);
            }
        }
        await PressOpeningButton(game, "Settle");
        await CapturePlate("victory-report");
        await PressOpeningButton(game, "Proceed");
        if (game.GetChildren().OfType<StoryScreen>().SingleOrDefault() is not { PresentedId: "c01/aftermath-01" } aftermath)
            throw new InvalidOperationException("The settled victory did not advance to C01 roll call.");
        if (OS.GetCmdlineUserArgs().Contains("--check-c01-crossing-brief"))
        {
            CheckCrossingDialogueChrome(aftermath);
            if (aftermath.FindChild("StoryBeat", true, false) is not Label beat || !beat.Text.Contains("温恩", StringComparison.Ordinal))
                throw new InvalidOperationException("The actual lit-ferry route must preserve the payoff of hearing the ferryman's name.");
            GD.Print("C01_CROSSING_WEN_PAYOFF_OK");
        }
        await CapturePlate("roll-call");
        GD.Print("C01_LIVE_SUMMARY_AND_ROLL_CALL_OK");

        static BoardCell Cell(JsonNode value) => new(value["x"]!.GetValue<int>(),value["y"]!.GetValue<int>());
        static Key Direction(BoardCell a, BoardCell b) => (b.X-a.X,b.Y-a.Y) switch
        {
            (-1,0) => Key.Left, (1,0) => Key.Right, (0,-1) => Key.Up, (0,1) => Key.Down,
            _ => throw new InvalidOperationException("Stored route is not cardinal.")
        };

        async Task WaitReady(bool permitResult)
        {
            var deadline = Time.GetTicksMsec() + 90000;
            while (Time.GetTicksMsec() < deadline)
            {
                if (FindBattleScreen(game) == battle && !battle.IsInputBlocked && !battle.Board.IsPresenting
                    && battle.FindChild("EndTurn",true,false) is Button { Disabled:false })
                    return;
                if (permitResult && game.FindChild("Settle",true,false) is Button { Disabled:false })
                    return;
                await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
            }
            await CapturePlate("live-timeout");
            throw new InvalidOperationException($"No return to human control or result at revision {battle.DisplayedRevision}; " +
                $"presentation={battle.Board.IsPresenting}, inputBlocked={battle.IsInputBlocked}.");
        }

        async Task PressOrder(string key)
        {
            var button = battle.FindChildren("*", "Button", true, false).OfType<Button>()
                .Single(x => x.GetMeta("hud_key","").AsString() == key && x.IsVisibleInTree() && !x.Disabled);
            button.GrabFocus();
            if (!button.HasFocus())
                throw new InvalidOperationException("The visible order did not receive focus: " + key);
            await PressReviewKey(Key.Enter);
            viewport.GuiReleaseFocus();
        }

        async Task Aim(BoardCell at)
        {
            var target = battle.Selection?.TargetSubjects.Single(x => x.Cell == at)
                ?? throw new InvalidOperationException("The actual target options omitted stored target " + at);
            TacticalHit[] choices = target.Kind switch
            {
                TacticalTargetKind.Unit => [TacticalHit.Unit(at,target.UnitId!.Value)],
                TacticalTargetKind.Object => [TacticalHit.Object(at)],
                _ => [TacticalHit.Ground(at), TacticalHit.Object(at)]
            };
            var point = choices.Select(hit => CampaignNavigationPointer.Find(battle,hit)).FirstOrDefault(v=>v.HasValue);
            if (point is { } p)
            {
                viewport.NotifyMouseEntered();
                using var motion = new InputEventMouseMotion { Position=p,GlobalPosition=p };
                viewport.PushInput(motion,true);
                foreach (var down in new[] {true,false})
                {
                    using var mouse=new InputEventMouseButton { Position=p,GlobalPosition=p,ButtonIndex=MouseButton.Left,Pressed=down };
                    viewport.PushInput(mouse,true);
                }
                await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
                return;
            }
            throw new InvalidOperationException("Recorded target has no actual visible click pixel " + at);
        }
    }
}
