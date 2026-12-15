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
        var initial = FindBattleScreen(game) ?? throw new InvalidOperationException("Missing mounted C01 opening.");
        var engine = new Empire.Core.Engine.BattleEngine(PresentationJson.Load<JsonArray>("res://data/content-packs.json"));
        var (save, attack, defender) = C01MissionChecks.MillContactWitness(engine);
        SaveFile.WriteDocument(ProjectSettings.GlobalizePath(GrayFlagGame.SavePath), save);
        await PressReviewKey(Key.F9);
        var battle = FindBattleScreen(game) ?? throw new InvalidOperationException("The formal game did not reopen the contact witness.");
        if (battle == initial) throw new InvalidOperationException("The formal game's F9 load did not change the battle.");
        var board = battle.Board;
        var hud = battle.GetNode<TacticalHud>("TacticalHud");
        var viewport = GetViewport();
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

        await Record("mill-bridge-contact");
        await PlaceOrder(attack);
        await PressReviewKey(Key.A);
        var at = Cell(attack["command"]!["target"]!);
        var hit = TacticalHit.Unit(at, defender);
        var point = CampaignNavigationPointer.Find(battle, hit)
            ?? throw new InvalidOperationException("An actual pixel of the C01 defender is not targetable.");
        var revision = battle.DisplayedRevision!.Value;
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
