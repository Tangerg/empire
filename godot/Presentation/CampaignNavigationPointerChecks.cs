#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Empire.Presentation.Tactical;
using Empire.Core.Determinism;
using Empire.Localization;
using Godot;

namespace Empire.Presentation;

public partial class CampaignNavigationChecks
{
    private async Task CheckPointerHudRetention()
    {
        ResetAutosave();
        var game = MountGame();
        try
        {
            await Activate(Button(View<CampaignMenuScreen>(game), "NewCampaign"));
            while (Campaign(game).Node()["type"]!.GetValue<string>() == "story")
                await CompleteStory(game);
            await Activate(Buttons(View<StoryScreen>(game)).First(button => button.Name.ToString().StartsWith("Choice_", StringComparison.Ordinal)));
            await Activate(Button(View<CampaignStagingScreen>(game), "StartBattle"));
            game.ProcessMode = ProcessModeEnum.Inherit;
            await Layout();
            var session = Campaign(game).Battle!;
            var screen = View<BattleScreen>(game);
            var map = (Control)screen.FindChild("MapArea", true, false);
            var hud = (TacticalHud)screen.FindChild("TacticalHud", true, false);
            var viewport = GetViewport();
            viewport.NotifyMouseEntered();
            foreach (var pressed in new[] { true, false })
            {
                using var key = new InputEventKey { Keycode = Key.Space, PhysicalKeycode = Key.Space, Pressed = pressed };
                viewport.PushInput(key, true);
            }
            await Layout();
            var selected = screen.SelectedUnitId ?? throw new InvalidOperationException("Native Space did not select a formal actor.");
            var queries = session.GetTacticalQueries(0);
            var points = new List<BoardCell>();
            void Motion(Vector2 at)
            {
                using var input = new InputEventMouseMotion { Position = at, GlobalPosition = at };
                viewport.PushInput(input, true);
            }
            void CheckTile(BoardCell cell, int? inspect)
            {
                var projection = hud.Projection!;
                var expected = session.ProjectHud(projection.Stamp, screen.Selection!, TacticalHit.Ground(cell), inspect, false)
                    .Sections.Single(section => section.Key == "tile");
                var actual = projection.Sections.SingleOrDefault(section => section.Key == "tile");
                var labels = hud.FindChild("tile", true, false) is { } nativeTile
                    ? nativeTile.FindChildren("*", "Label", true, false).OfType<Label>().Select(label => label.Text)
                    : Array.Empty<string>();
                Require(actual is not null && actual.Title == expected.Title && actual.Rows.SequenceEqual(expected.Rows)
                    && expected.Rows.All(row => labels.Contains(row.Label)),
                    $"Every native pointer cell must refresh its canonical terrain facts and coordinate labels, including idle inspection. Cell={cell}, expected={expected.Title}: {string.Join(" | ", expected.Rows)}, actual={actual?.Title}: {(actual is null ? "(none)" : string.Join(" | ", actual.Rows))}, labels={string.Join(" | ", labels)}.");
            }
            foreach (var cell in queries.MoveStops(selected))
            {
                var pixel = CampaignNavigationPointer.Find(screen, TacticalHit.Ground(cell));
                if (pixel is null)
                    continue;
                var point = pixel.Value;
                Motion(point);
                if (viewport.GuiGetHoveredControl() == map)
                    points.Add(cell);
                if (points.Count == 16)
                    break;
            }
            Require(points.Count >= 2 && screen.Selection?.UnitId == selected && screen.Selection.Kind == TacticalSelectionKind.Unit,
                "The formal battle must offer distinct native-reachable ground cells while its actor stays selected.");
            await Layout();
            var before = Digest(session.Snapshot());
            var names = new[] { "crownPlate", "objectivesPlate", "unit", "PortraitTray", "PortraitMedallion", "Details", "unit-details", "stances", "formations", "roster", "commands", "DossierButton", "SelectionHint" };
            var selectedHint = hud.Projection!.Hint;
            var retained = names.Select(name => hud.FindChild(name, true, false)
                ?? throw new InvalidOperationException("Missing formal HUD subtree: " + name)).ToArray();
            for (var sample = 0; sample < 3; sample++)
            {
                long allocated = 0;
                double elapsed = 0;
                foreach (var point in points)
                {
                    // Camera/HUD reflow and idle silhouettes can change which
                    // screen pixel represents this canonical cell. Locate an
                    // actual hit before measuring only the delivered motion.
                    var pixel = CampaignNavigationPointer.Find(screen, TacticalHit.Ground(point))
                        ?? throw new InvalidOperationException($"Ground cell {point} is no longer reachable by pointer.");
                    var timer = System.Diagnostics.Stopwatch.StartNew();
                    var start = GC.GetAllocatedBytesForCurrentThread();
                    Motion(pixel);
                    allocated += GC.GetAllocatedBytesForCurrentThread() - start;
                    timer.Stop();
                    elapsed += timer.Elapsed.TotalMilliseconds;
                    Require(viewport.GuiGetHoveredControl() == map && screen.Selection?.UnitId == selected,
                        "Measured mouse motion must reach the actual map without losing the acting unit.");
                    Require(hud.Projection!.Hint == selectedHint, "Measured terrain movement leaves the selected-unit instruction unchanged.");
                    Require(retained.All(node => GodotObject.IsInstanceValid(node) && node.IsInsideTree()
                        && ReferenceEquals(node, hud.FindChild(node.Name, true, false))),
                        "Pointer-only changes must retain unchanged native HUD sections, portraits and dossier controls instead of reshaping their text.");
                    CheckTile(point, selected);
                    await Layout();
                }
                GD.Print($"POINTER_HUD sample={sample} cells={points.Count} allocated={allocated} ms={elapsed:F3}");
                Require(allocated < points.Count * 2L * 1024 * 1024,
                    "Repeated pointer previews must reuse the snapshot movement field instead of allocating a new traversal for every movement, path and threat query.");
            }
            var objectives = (VBoxContainer)hud.FindChild("objectives", true, false);
            var objectiveToggle = objectives.GetChildren().OfType<Button>().Single();
            objectiveToggle.ButtonPressed = false;
            Require(!objectives.GetNode<Control>("Content").Visible, "Retained objective disclosure must still collapse after pointer refreshes.");
            objectiveToggle.ButtonPressed = true;
            Require(objectives.GetNode<Control>("Content").Visible, "Retained objective disclosure must still expand after pointer refreshes.");
            var opener = (Button)hud.FindChild("DossierButton", true, false);
            Motion(opener.GetGlobalRect().GetCenter());
            await Layout();
            opener = (Button)hud.FindChild("DossierButton", true, false);
            var buttonPoint = opener.GetGlobalRect().GetCenter();
            Require(viewport.GuiGetHoveredControl() == opener,
                "A retained dossier opener stays above newly mounted portrait trays and receives native pointer input.");
            foreach (var pressed in new[] { true, false })
            {
                using var input = new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = pressed, Position = buttonPoint, GlobalPosition = buttonPoint };
                viewport.PushInput(input, true);
            }
            await Layout();
            var popup = (PopupPanel)hud.FindChild("UnitDossier", true, false);
            Require(popup.Visible, "A real pointer click must still open the dossier after repeated HUD retention.");
            var unitDetails = (VBoxContainer)hud.FindChild("unit-details", true, false);
            var toggle = unitDetails.GetChildren().OfType<Button>().Single();
            Require(toggle.ButtonPressed && unitDetails.GetNode<Control>("Content").Visible,
                "The named dossier entry opens its unit details before keyboard reading.");
            toggle.GrabFocus();
            foreach (var open in new[] { false, true })
            {
                foreach (var pressed in new[] { true, false })
                {
                    using var key = new InputEventKey { Keycode = Key.Space, PhysicalKeycode = Key.Space, Pressed = pressed };
                    popup.PushInput(key, true);
                }
                await Layout();
                Require(toggle.ButtonPressed == open && unitDetails.GetNode<Control>("Content").Visible == open,
                    "Native keyboard activation must continue toggling a retained dossier disclosure.");
            }
            Press((Button)hud.FindChild("DossierClose", true, false));
            await Layout();
            Require(!popup.Visible && ((Button)hud.FindChild("DossierButton", true, false)).HasFocus(),
                "Closing the refreshed dossier must return focus to its live opener.");
            var focusedOpener = (Button)hud.FindChild("DossierButton", true, false);
            Motion(CampaignNavigationPointer.Find(screen, TacticalHit.Ground(points[0]))
                ?? throw new InvalidOperationException("Focused dossier requires a selectable ground pixel."));
            await Layout();
            Require(GodotObject.IsInstanceValid(focusedOpener) && focusedOpener.IsInsideTree() && focusedOpener.HasFocus(),
                "Moving the pointer over another terrain cell must preserve keyboard focus returned to the dossier opener.");
            foreach (var pressed in new[] { true, false })
            {
                using var key = new InputEventKey { Keycode = Key.Space, PhysicalKeycode = Key.Space, Pressed = pressed };
                viewport.PushInput(key, true);
            }
            await Layout();
            Require(popup.Visible && screen.SelectedUnitId == selected,
                "Space after pointer-only terrain inspection must reopen the focused dossier, not cycle the acting unit.");
            Press((Button)hud.FindChild("DossierClose", true, false));
            await Layout();
            for (var press = 0; press < 2; press++)
            {
                foreach (var pressed in new[] { true, false })
                {
                    using var key = new InputEventKey { Keycode = Key.Escape, PhysicalKeycode = Key.Escape, Pressed = pressed };
                    viewport.PushInput(key, true);
                }
                await Layout();
                if (press == 0)
                    Require(viewport.GuiGetFocusOwner() is null && screen.Selection?.UnitId == selected,
                        "The first Escape returns dossier-opener focus to the map without discarding the selected actor.");
            }
            Require(screen.Selection?.Kind == TacticalSelectionKind.Idle,
                "Native Escape must return the selected actor to idle map inspection.");
            var idleInstruction = hud.FindChild("SelectionHint", false, false);
            var idleBacking = hud.FindChild("InstructionTray", false, false);
            Require(idleInstruction is not null && idleBacking is not null, "Actual idle play mounts guidance with its own backing.");
            var recruitment = session.GetTacticalQueries(0);
            var canRecruit = recruitment.InteractiveCells.Any(recruitment.CanOpenRecruitment);
            var idleHint = GodotTextCatalog.LoadSimplifiedChinese().Format(canRecruit ? "ui.hud.selection.idle_recruit" : "ui.hud.selection.idle");
            // Escape and HUD reflow can reframe the board. Re-register the
            // same canonical cells against the currently mounted presentation,
            // not stale screen coordinates captured with a selected actor.
            points = points.Where(cell => CampaignNavigationPointer.Find(screen, TacticalHit.Ground(cell)).HasValue).ToList();
            Require(points.Count >= 2, "Idle inspection must retain multiple selectable ground cells.");
            for (var sample = 0; sample < 3; sample++)
            {
                long allocated = 0;
                double elapsed = 0;
                foreach (var point in points)
                {
                    // Camera/HUD reflow and idle silhouettes can change which
                    // screen pixel represents this canonical cell. Locate an
                    // actual hit before measuring only the delivered motion.
                    var pixel = CampaignNavigationPointer.Find(screen, TacticalHit.Ground(point))
                        ?? throw new InvalidOperationException($"Ground cell {point} is no longer reachable by pointer.");
                    var timer = System.Diagnostics.Stopwatch.StartNew();
                    var start = GC.GetAllocatedBytesForCurrentThread();
                    Motion(pixel);
                    allocated += GC.GetAllocatedBytesForCurrentThread() - start;
                    timer.Stop();
                    elapsed += timer.Elapsed.TotalMilliseconds;
                    Require(viewport.GuiGetHoveredControl() == map && screen.Selection?.Kind == TacticalSelectionKind.Idle
                        && hud.Projection!.Hint == idleHint,
                        "Idle pointer motion must reach the real map and preserve the canonical recruitment guidance.");
                    Require(ReferenceEquals(idleInstruction, hud.FindChild("SelectionHint", false, false))
                        && ReferenceEquals(idleBacking, hud.FindChild("InstructionTray", false, false)),
                        "Idle terrain motion must retain unchanged native instructions and their pointer backing.");
                    CheckTile(point, null);
                    await Layout();
                }
                GD.Print($"POINTER_IDLE sample={sample} cells={points.Count} allocated={allocated} ms={elapsed:F3}");
                Require(allocated < points.Count * 2L * 1024 * 1024,
                    "Idle pointer inspection must not rescan recruitment across the unchanged battle map on every hover.");
            }
            Require(Digest(session.Snapshot()) == before && session.Revision == 0,
                "Pointer motion and retained dossier interactions must not mutate canonical battle state.");
            await CheckBattleTabEntry(game);
        }
        finally { Retire(game); }
    }

    private async Task CheckBattleTabEntry(Empire.Application.GrayFlagGame game)
    {
        var windowSize = GetWindow().Size;
        try
        {
            GetWindow().Size = new Vector2I(1280, 812);
            await Layout();
            await Layout();
            var screen = View<BattleScreen>(game);
            var session = Campaign(game).Battle!;
            var original = EcmaJson.Stringify(session.Snapshot());
            var map = (Control)screen.FindChild("MapArea", true, false);
            var hud = (TacticalHud)screen.FindChild("TacticalHud", true, false);
            var viewport = GetViewport();
            void Motion(Vector2 at)
            {
                using var input = new InputEventMouseMotion { Position = at, GlobalPosition = at };
                Input.ParseInputEvent(input);
            }
            void Click(Vector2 at)
            {
                foreach (var down in new[] { true, false })
                {
                    using var input = new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = down, Position = at, GlobalPosition = at };
                    Input.ParseInputEvent(input);
                }
            }
            void KeyPress(Key key, bool shift = false, bool echo = false, int modifier = 0)
            {
                foreach (var down in new[] { true, false })
                {
                    using var input = new InputEventKey
                    {
                        Keycode = key,
                        PhysicalKeycode = key,
                        Pressed = down,
                        ShiftPressed = shift,
                        Echo = down && echo,
                        CtrlPressed = modifier == 1,
                        AltPressed = modifier == 2,
                        MetaPressed = modifier == 3
                    };
                    Input.ParseInputEvent(input);
                }
            }
            async Task ClickControl(Button button)
            {
                var at = button.GetGlobalRect().GetCenter();
                if (button.GetWindow() != GetWindow())
                    at += new Vector2(button.GetWindow().Position.X, button.GetWindow().Position.Y);
                Motion(at);
                await Layout();
                Require(button.GetViewport().GuiGetHoveredControl() == button, "Production pointer reaches " + button.Name);
                Click(at);
                await Layout();
            }
            Vector2? actorPixel = null;
            TacticalUnit? actor = null;
            var queries = session.GetTacticalQueries(0);
            foreach (var id in queries.Actors())
            {
                var candidate = queries.Unit(id)!;
                var pixel = CampaignNavigationPointer.Find(screen, TacticalHit.Unit(candidate.At, candidate.Id));
                if (pixel is { } global)
                {
                    Motion(global);
                    await Layout();
                    if (viewport.GuiGetHoveredControl() == map)
                    {
                        actorPixel = global;
                        actor = candidate;
                    }
                }
                if (actorPixel is not null)
                    break;
            }
            Require(actorPixel is not null, "Actual production campaign opening has an opaque native-reachable actor pixel.");
            async Task SelectActor()
            {
                Motion(actorPixel!.Value);
                await Layout();
                Require(viewport.GuiGetHoveredControl() == map, "Actual production actor click reaches the map.");
                Click(actorPixel.Value);
                await Layout();
                Require(screen.Selection?.Kind == TacticalSelectionKind.Unit && screen.SelectedUnitId == actor!.Id,
                    "Actual production map click selects its canonical actor.");
                Require(viewport.GuiGetFocusOwner() is null, "Actual production map click naturally clears control focus, without a test focus reset.");
            }
            await SelectActor();
            var selected = screen.Selection;
            void Unchanged(string step) => Require(screen.Selection == selected && session.Revision == 0
                && session.Events.Count == 0 && session.ActionLog.Count == 0 && EcmaJson.Stringify(session.Snapshot()) == original,
                "Production keyboard inspection remains read-only: " + step);
            GD.Print($"PRODUCTION_TAB_CONTEXT game={game.GetPath()} screen={screen.GetPath()} focus={viewport.GuiGetFocusOwner()?.Name} rootFocus={GetWindow().HasFocus()} state={StateDigest.Hash(session.Snapshot())}");
            foreach (var modifier in new[] { 1, 2, 3 })
            {
                KeyPress(Key.Tab, modifier: modifier);
                await Layout();
                Require(viewport.GuiGetFocusOwner() is null, "Modified Tab cannot establish battlefield HUD focus.");
                Unchanged("modified Tab");
            }
            KeyPress(Key.Tab, echo: true);
            await Layout();
            Require(viewport.GuiGetFocusOwner() is null, "Repeated Tab cannot start a new battlefield focus traversal.");
            KeyPress(Key.Tab);
            await Layout();
            var forward = viewport.GuiGetFocusOwner();
            Require(forward is not null && screen.IsAncestorOf(forward),
                "Actual GrayFlagGame activated battle must enter native HUD focus on the first fresh Tab after a real map click.");
            Unchanged("first forward Tab");
            KeyPress(Key.Escape);
            await Layout();
            Require(viewport.GuiGetFocusOwner() is null && screen.Selection == selected,
                "The first production Escape releases HUD focus without discarding selection.");
            KeyPress(Key.Escape);
            await Layout();
            Require(screen.Selection?.Kind == TacticalSelectionKind.Idle,
                "The second production Escape closes selection before the next independent map click.");
            await SelectActor();
            KeyPress(Key.Tab, shift: true);
            await Layout();
            var backward = viewport.GuiGetFocusOwner();
            Require(backward is not null && screen.IsAncestorOf(backward) && backward != forward,
                "Actual GrayFlagGame Shift+Tab starts native reverse traversal from the map.");
            Unchanged("first reverse Tab");
            var expectedNext = backward!.FindNextValidFocus();
            KeyPress(Key.Tab);
            await Layout();
            Require(viewport.GuiGetFocusOwner() == expectedNext, "After entry, ordinary Tab follows the focused control's native traversal.");
            var entry = (Button)hud.FindChild("DossierButton", true, false);
            var route = new List<string>();
            for (var i = 0; i < screen.FindChildren("*", "Button", true, false).Count + 2 && !entry.HasFocus(); i++)
            {
                KeyPress(Key.Tab);
                await Layout();
                route.Add(viewport.GuiGetFocusOwner()?.Name.ToString() ?? "none");
            }
            Require(entry.HasFocus(), "Production native Tab reaches DossierButton: " + string.Join(", ", route));
            KeyPress(Key.Enter);
            await Layout();
            Require(hud.DossierVisible, "Production native Tab/Enter opens the selected actor dossier.");
            var dossier = (PopupPanel)hud.FindChild("UnitDossier", true, false);
            var rootFocus = viewport.GuiGetFocusOwner();
            KeyPress(Key.Tab);
            await Layout();
            Require(dossier.GuiGetFocusOwner() is { } dossierFocus && dossier.IsAncestorOf(dossierFocus)
                && viewport.GuiGetFocusOwner() == rootFocus, "An open dossier owns native Tab without the battlefield stealing its focus.");
            await ClickControl((Button)hud.FindChild("DossierClose", true, false));
            await ClickControl((Button)screen.FindChild("SystemMenuButton", true, false));
            var system = (PopupPanel)screen.FindChild("SystemMenu", true, false);
            rootFocus = viewport.GuiGetFocusOwner();
            KeyPress(Key.Tab);
            await Layout();
            Require(system.Visible && system.GuiGetFocusOwner() is { } systemFocus && system.IsAncestorOf(systemFocus)
                && viewport.GuiGetFocusOwner() == rootFocus, "An open system menu owns native Tab without the battlefield stealing its focus.");
            system.Hide();
            await Layout();
            Unchanged("dossier and system Tab ownership");
            GD.Print($"PRODUCTION_TAB_ENTRY_OK {assertions} assertions; forward={forward!.Name}; reverse={backward.Name}; real campaign menu/story/choice/staging/Activate path; no battle actions");
        }
        finally
        {
            GetWindow().Size = windowSize;
            await Layout();
        }
    }
}
