#nullable enable
using System;
using System.Linq;
using System.IO;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Empire.Application;
using Empire.Presentation.Tactical;
using Godot;

namespace Empire.Presentation;

public partial class NativeCapture
{
    private async Task CaptureC01Contact(GrayFlagGame game, bool capture)
    {
        var battle = FindBattleScreen(game) ?? throw new InvalidOperationException("Missing mounted C01 opening.");
        var board = battle.Board;
        var hud = battle.GetNode<TacticalHud>("TacticalHud");
        var viewport = GetViewport();
        var actions = PresentationJson.Load<JsonObject>("res://tests/native/c01-lower-victory.json")["actions"]!.AsArray();
        viewport.NotifyMouseEntered();

        async Task Frames(int count = 2)
        {
            for (var i = 0; i < count; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        }

        async Task Settle(long revision)
        {
            for (var frame = 0; frame < 480; frame++)
            {
                if (!board.IsPresenting && !battle.IsInputBlocked && battle.DisplayedRevision >= revision
                    && battle.FindChild("EndTurn", true, false) is Button { Disabled: false })
                    return;
                if (board.IsPresenting) board.AdvancePresentation(.24);
                await Frames(1);
            }
            throw new InvalidOperationException($"No return to human battle input at/after revision {revision}.");
        }

        async Task Record(string stage)
        {
            if (capture)
            {
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                SaveViewportPng(Path.Combine(_directory, $"native-{++_sequence:000}-{stage}.png"), checkOpeningSize: true);
            }
            GD.Print($"C01_CONTACT {stage} {_openingSize} revision={battle.DisplayedRevision}");
        }

        static BoardCell Cell(JsonNode at) => new(at["x"]!.GetValue<int>(), at["y"]!.GetValue<int>());
        async Task PlaceOrder(JsonObject order)
        {
            var id = order["unit"]!.GetValue<int>();
            await PressOpeningButton(game, "PartyUnit_" + id);
            viewport.GuiReleaseFocus();
            BoardCell? before = null;
            foreach (var part in order["path"]!.AsArray().Select(node => Cell(node!)))
            {
                if (before is { } start)
                {
                    var step = (part.X - start.X, part.Y - start.Y) switch
                    {
                        (-1, 0) => Key.Left, (1, 0) => Key.Right,
                        (0, -1) => Key.Up, (0, 1) => Key.Down,
                        _ => throw new InvalidOperationException("The reviewed C01 contact path uses cardinal steps.")
                    };
                    await PressReviewKey(step);
                }
                before = part;
            }
            await PressReviewKey(Key.Enter);
            if (battle.Selection is not { Kind: TacticalSelectionKind.Destination } selected
                || selected.UnitId != id || selected.Destination != before)
                throw new InvalidOperationException($"C01 contact destination mismatch: {id} → {before}, actual {battle.Selection?.Destination}.");
        }

        void Move(Vector2 point)
        {
            using var motion = new InputEventMouseMotion { Position = point, GlobalPosition = point };
            viewport.PushInput(motion, true);
        }

        async Task Click(Vector2 point)
        {
            Move(point);
            foreach (var down in new[] { true, false })
            {
                using var mouse = new InputEventMouseButton
                {
                    Position = point, GlobalPosition = point, ButtonIndex = MouseButton.Left, Pressed = down
                };
                viewport.PushInput(mouse, true);
            }
            await Frames();
        }

        var quietIdle = OS.GetCmdlineUserArgs().Contains("--check-c01-quiet-idle");
        if (quietIdle && (hud.FindChild("InstructionTray", true, false) is not Panel { Visible: true }
            || hud.Projection!.Hint.Length == 0))
            throw new InvalidOperationException("A first-turn player still needs the normal opening controls.");
        await Record("opening");
        foreach (var order in actions.Take(7))
        {
            var next = battle.DisplayedRevision!.Value + 1;
            await PlaceOrder(order!.AsObject());
            await PressReviewKey(Key.W);
            await Settle(next);
        }
        var firstEnemy = battle.DisplayedRevision!.Value;
        await PressOpeningButton(game, "EndTurn");
        await Settle(firstEnemy + 2);
        if (quietIdle)
        {
            if (battle.Selection?.Kind != TacticalSelectionKind.Idle || hud.Projection!.Hint.Length != 0
                || hud.FindChild("InstructionTray", true, false) is not null
                || hud.FindChild("EndTurn", true, false) is Button { Disabled: true }
                || battle.FindChild("NextUnit", true, false) is not Button { Disabled: false })
                throw new InvalidOperationException("The repeated tutorial must leave mid-battle idle without affecting actionable controls.");
            await Record("quiet-field-idle");
        }
        if (OS.GetCmdlineUserArgs().Contains("--check-c01-contextual-occlusion"))
        {
            var revisionBeforeCues = battle.DisplayedRevision;
            Move(new(480, 100));
            await Frames();
            var layer = board.FindChild("OccludedUnitCues", true, false) as Node2D
                ?? throw new InvalidOperationException("The actual post-enemy-turn C01 board needs an occlusion cue layer.");
            var activeCue = layer.GetChildren().OfType<Sprite2D>()
                .Where(item => item.Name.ToString().StartsWith("UnitCue_", StringComparison.Ordinal))
                .FirstOrDefault(item => board.Pick(board.ToLocal(item.GlobalPosition)) is { Kind: TacticalHitKind.Unit })
                ?? throw new InvalidOperationException("At least one naturally obscured, visible actor must have a real marker hit.");
            var cueId = int.Parse(activeCue.Name.ToString()["UnitCue_".Length..], System.Globalization.CultureInfo.InvariantCulture);
            var cuePoint = activeCue.GetGlobalTransformWithCanvas().Origin;
            var quietLeader = layer.GetNode<Line2D>($"UnitCueLeader_{cueId}");
            if (!Mathf.IsEqualApprox(activeCue.Modulate.A, .78f) || !Mathf.IsEqualApprox(quietLeader.Modulate.A, .28f))
                throw new InvalidOperationException("An unselected occluded marker remains findable, with a quiet connector.");
            await Record("occluded-cue-passive");
            Move(cuePoint);
            await Frames();
            layer = (Node2D)board.FindChild("OccludedUnitCues", true, false);
            var focused = layer.GetNode<Sprite2D>($"UnitCue_{cueId}");
            var leader = layer.GetNode<Line2D>($"UnitCueLeader_{cueId}");
            if (!Mathf.IsEqualApprox(focused.Modulate.A, 1) || !Mathf.IsEqualApprox(leader.Modulate.A, 1)
                || board.Pick(board.ToLocal(focused.GlobalPosition))?.UnitId != cueId || battle.DisplayedRevision != revisionBeforeCues)
                throw new InvalidOperationException("Hover should strengthen the same real actor cue but never alter its hit or issue an order.");
            await Record("occluded-cue-focused");
            await Click(focused.GetGlobalTransformWithCanvas().Origin);
            if (battle.DisplayedRevision != revisionBeforeCues)
                throw new InvalidOperationException("Inspecting a cue at rest must not issue a tactical order.");
            GD.Print($"C01_OCCLUDED_CUE_CONTEXT_AND_PICK_OK unit={cueId}");
            viewport.GuiReleaseFocus();
        }
        var attack = actions[17]!.AsObject();
        await PlaceOrder(attack);
        if (quietIdle && (hud.FindChild("InstructionTray", true, false) is not Panel { Visible: true }
            || hud.Projection!.Hint.Length == 0))
            throw new InvalidOperationException("Choosing a destination must still mount contextual guidance.");
        if (quietIdle)
        {
            GD.Print("C01_FIRST_AND_CONTEXTUAL_GUIDANCE_WITH_QUIET_LATER_IDLE_OK");
            await Record("contextual-field-guide");
        }
        await PressReviewKey(Key.A);
        var at = Cell(attack["command"]!["target"]!);
        var hit = TacticalHit.Unit(at, 10);
        var point = CampaignNavigationPointer.Find(battle, hit)
            ?? throw new InvalidOperationException("An actual pixel of the C01 opposing archer is not targetable.");
        var revision = battle.DisplayedRevision!.Value;
        if (OS.GetCmdlineUserArgs().Contains("--capture-c01-preview-switch"))
        {
            Move(point);
            await Frames();
            if (battle.Selection?.PreviewTarget != hit || battle.DisplayedRevision != revision)
                throw new InvalidOperationException("Hovering the live archer must preview without issuing a command.");
            await Record("exchange-preview-held");
            viewport.NotifyMouseExited();
            await Frames();
            if (battle.Selection?.PreviewTarget is not null || battle.DisplayedRevision != revision
                || hud.Projection?.Sections.Any(section => section.Key == "forecast") == true)
                throw new InvalidOperationException("The native pointer leaving the battlefield window must clear the forecast without issuing a command.");
            await Record("exchange-preview-cleared");
            viewport.NotifyMouseEntered();
        }
        Move(point);
        await Frames();
        var forecast = hud.FindChild("forecastPlate", true, false) as Control
            ?? throw new InvalidOperationException("Pointer targeting must show the inline exchange.");
        var health = hud.FindChild("ForecastRemaining", true, false) as Control
            ?? throw new InvalidOperationException("The duel must show remaining and at-risk health.");
        var button = hud.FindChildren("*", "Button", true, false).OfType<Button>()
            .Single(control => control.GetMeta("hud_key", "").AsString() == "target/confirm-preview");
        var exchange = hud.Projection!.Sections.Single(section => section.Key == "forecast");
        var loss = exchange.Rows.Single(row => row.Key == "strike").Gauge;
        if (loss is not { Before: { } hpBefore } || loss.Value >= hpBefore || !forecast.GetGlobalRect().Encloses(button.GetGlobalRect())
            || !new Rect2(Vector2.Zero, _openingSize).Encloses(forecast.GetGlobalRect()))
            throw new InvalidOperationException("The lawful strike and its complete confirmation must be visible inside the viewport.");
        if (OS.GetCmdlineUserArgs().Contains("--check-c01-exchange-priority"))
        {
            var attackerCard = hud.FindChild("attacker", true, false) as Control
                ?? throw new InvalidOperationException("Missing acting-unit forecast.");
            var recipientCard = hud.FindChild("recipient", true, false) as Control
                ?? throw new InvalidOperationException("Missing receiving-unit forecast.");
            CheckImpact(attackerCard, "受到反击", "−22", "92", "70");
            CheckImpact(recipientCard, "受到主击", "−34", "60", "26");
            if (attackerCard.GetGlobalRect().End.X >= recipientCard.GetGlobalRect().Position.X
                || attackerCard.GetGlobalRect().Intersects(button.GetGlobalRect())
                || recipientCard.GetGlobalRect().Intersects(button.GetGlobalRect()))
                throw new InvalidOperationException("Forecast lanes must keep attacker, recipient, and confirmation distinct.");
            GD.Print("C01_EXCHANGE_PRIORITY_OK counter=−22 hp=92→70 strike=−34 hp=60→26");
        }

        void CheckImpact(Control card, string caption, string magnitude, string before, string after)
        {
            foreach (var (key, expected) in new[]
            {
                ("ImpactCaption", caption), ("ImpactValue", magnitude), ("HealthBefore", before), ("HealthAfter", after)
            })
            {
                if (card.FindChild(key, true, false) is not Label label || label.Text != expected || label.GetLineCount() != 1
                    || !card.GetGlobalRect().Encloses(label.GetGlobalRect()))
                    throw new InvalidOperationException($"Expected distinct native forecast label '{expected}' in {card.Name}.");
            }
        }

        await Record("exchange-preview");
        await Click(health.GetGlobalRect().GetCenter());
        if (battle.DisplayedRevision != revision || !GodotObject.IsInstanceValid(button)
            || !button.IsInsideTree() || battle.Selection?.PreviewTarget != hit)
            throw new InvalidOperationException("The passive forecast must not consume an order, replace Confirm, or lose its displayed target.");
        Move(button.GetGlobalRect().GetCenter());
        await Frames();
        if (!ReferenceEquals(button, viewport.GuiGetHoveredControl()) || battle.DisplayedRevision != revision
            || battle.Selection?.PreviewTarget != hit)
            throw new InvalidOperationException("The first confirming click must still have both its native button and its exact preview.");
        var attacker = attack["unit"]!.GetValue<int>();
        var strikes = 0;
        void Presented(BattlePresentationTransition transition, int index)
        {
            var receipt = transition.Events[index];
            if (receipt.GetProperty("type").ValueEquals("attack")
                && receipt.GetProperty("attacker").GetInt32() == attacker && receipt.GetProperty("defender").GetInt32() == hit.UnitId)
                strikes++;
        }
        board.EventPresented += Presented;
        try
        {
            await Click(button.GetGlobalRect().GetCenter());
            await Settle(revision + 1);
            if (battle.DisplayedRevision != revision + 1 || strikes != 1 || battle.Selection?.Kind != TacticalSelectionKind.Idle)
                throw new InvalidOperationException("One mouse click must play exactly one real attack, then return to the board.");
        }
        finally { board.EventPresented -= Presented; }
        await Record("exchange-resolved");
        await PressOpeningButton(game, "Undo");
        await Settle(revision + 2);
        await Record("exchange-restored");
    }
}
