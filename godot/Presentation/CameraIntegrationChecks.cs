#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Empire.Application;
using Empire.Presentation.Feedback;
using Empire.Localization;
using Empire.Core.Engine;
using Empire.Presentation.Tactical;
using Godot;

namespace Empire.Presentation;

/// <summary>2D screen input and lifecycle regressions using a detached calibrated fixture and live later levels, not mounted C01 acceptance.</summary>
public partial class CameraIntegrationChecks : Node
{
    private int assertions;
    private JsonObject level = null!;
    private JsonArray packs = null!;
    private BattleEngine engine = null!;
    private GameText text = null!;
    private SessionPresentationText presentation = null!;
    private BattleText battleText = null!;
    private BattleScreen screen = null!;
    private Control map = null!;
    private Node2D world = null!;

    public override async void _Ready()
    {
        try
        {
            // The gesture and opaque-body probes below are calibrated to the
            // detached painted board, not to the current pixel-art opening.
            level = HistoricalPaintedC01Fixture.Level;
            packs = PresentationJson.Load<JsonArray>("res://data/content-packs.json");
            engine = new BattleEngine(packs);
            text = GodotTextCatalog.LoadSimplifiedChinese();
            presentation = BattleTextChecks.Session(engine, text);
            battleText = presentation.Battle;
            screen = new BattleScreen();
            AddChild(screen);
            screen.Board.AdvanceAnimationsAutomatically = false;
            var initial = new ProjectedSession(new GrayFlagSession(new(engine, presentation, new JsonArray()), level), false, false);
            Bind(initial);
            // This detached screen has a Node parent, not an application-sized Control.
            screen.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopLeft);
            screen.Size = new Vector2(
                ProjectSettings.GetSetting("display/window/size/viewport_width").AsInt32(),
                ProjectSettings.GetSetting("display/window/size/viewport_height").AsInt32());
            await Layout();
            map = (Control)screen.FindChild("MapArea", true, false);
            world = map.GetNode<Node2D>("World");
            await CheckPlayerAttackPreviewVisibility();
            await CheckPlayerAttackVisibility();
            await CheckStationaryAttackFocus();
            await CheckObjectiveLocations();
            Bind(initial);
            var snapshotReads = initial.SnapshotReads;
            map.EmitSignal(Control.SignalName.GuiInput, new InputEventMouseMotion { Position = Field(new Vector2(10.5f, 15.5f) * 32) });
            map.EmitSignal(Control.SignalName.GuiInput, new InputEventMouseMotion { Position = Field(new Vector2(10.6f, 15.5f) * 32) });
            Require(initial.SnapshotReads == snapshotReads, "Pointer freshness checks must not construct battle snapshots.");
            CheckHeldPointerProjection();
            await CheckOverlayViewport();
            // At 1920px the historical field is narrower than the viewport, so
            // horizontal panning is correctly clamped. Exercise free dragging on
            // a supported screen with real horizontal and vertical scroll room.
            screen.Size = new Vector2(1280, 720);
            await Layout();
            Bind(initial);
            CheckInitialAndGestures();
            CheckZoomLimits();
            CheckZoomAndResize();
            screen.Size = new Vector2(960, 640);
            await Layout();
            CheckStationaryPointerFocus();
            await CheckForecastHandoff();
            CheckCancellation();
            CheckOutsideTerrain();
            await CheckFollowAndBusyActions();
            await CheckTransientFeedback();
            await CheckUnmountAndRebind();
            await PaintedPickingChecks.CheckSouthRoad(this, Require);
            GD.Print($"Native camera screen integration passed: {assertions} assertions.");
            GetTree().Quit();
        }
        catch (Exception error) { GD.PushError(error.ToString()); GetTree().Quit(1); }
    }

    private async Task CheckPlayerAttackPreviewVisibility()
    {
        var c11 = PresentationJson.Load<JsonArray>("res://data/grayflag-campaign-levels.json").OfType<JsonObject>()
            .Single(value => value["id"]!.GetValue<string>() == "c01-11");
        var oldSize = screen.Size;
        screen.Size = new Vector2(1180, 812);
        foreach (var obscured in new[] { true, false })
        {
            var session = new GrayFlagSession(new(engine, presentation, new JsonArray()), c11);
            Bind(session, c11);
            await Layout();
            var state = session.Snapshot();
            var actor = state["units"]!.AsArray().OfType<JsonObject>().Single(unit => unit["key"]?.GetValue<string>() == "campaign-tasha");
            var target = state["units"]!.AsArray().OfType<JsonObject>().Single(unit => unit["key"]?.GetValue<string>() == "west-ghost");
            var targetHit = TacticalHit.Unit(new(6, 10), target["id"]!.GetValue<int>());
            screen.SelectHit(TacticalHit.Unit(new(4, 8), actor["id"]!.GetValue<int>()));
            screen.SelectHit(TacticalHit.Ground(new(4, 10)));
            var sourcePoint = screen.Board.Projection.CellCenter(new(4, 10));
            var targetPoint = screen.Board.Projection.CellCenter(new(6, 10));
            var midpoint = BoardField((sourcePoint + targetPoint) / 2);
            var desired = obscured ? new Vector2(900, 105) : new Vector2(590, 360);
            var pointer = new Vector2(500, 300);
            GuiButton(MouseButton.Middle, true, pointer);
            CapturedMove(pointer + desired - midpoint);
            CapturedButton(MouseButton.Middle, false, pointer + desired - midpoint);
            var origin = world.Position;
            var zoom = world.Scale;
            screen.SelectHit(targetHit);
            Require(session.Revision == 0 && !screen.IsPresenting && screen.Selection is { Kind: TacticalSelectionKind.Target, PreviewTarget: not null },
                "Choosing the visible lawful target must retain an uncommitted attack preview.");
            GD.Print($"PREVIEW_REVEAL obscured={obscured} origin={origin} final={world.Position} destination={screen.Selection?.Destination} target={screen.Selection?.PreviewTarget}");
            Require(obscured ? world.Position != origin : world.Position == origin,
                "Player preview framing must reveal obstructed combat but preserve an already readable manual camera.");
            Require(world.Scale == zoom, "Nearby player preview needs no zoom change.");
            foreach (var point in new[] { sourcePoint, targetPoint })
            {
                var visible = BoardField(point);
                Require(visible.X >= 96 && visible.X <= map.Size.X - 96
                    && visible.Y >= 210 && visible.Y <= map.Size.Y - 214,
                    "Player preview endpoints must leave room for actors below the objective paper and above command trays.");
            }
            Require(session.ActionLog.Count == 0 && session.Events.Count == 0,
                "Revealing an attack preview cannot dispatch or create any combat facts.");
        }
        screen.Size = oldSize;
    }

    private async Task CheckPlayerAttackVisibility()
    {
        var c11 = PresentationJson.Load<JsonArray>("res://data/grayflag-campaign-levels.json").OfType<JsonObject>()
            .Single(value => value["id"]!.GetValue<string>() == "c01-11");
        var oldSize = screen.Size;
        screen.Size = new Vector2(1180, 812);
        foreach (var obscured in new[] { true, false })
        {
            var session = new GrayFlagSession(new(engine, presentation, new JsonArray()), c11);
            Bind(session, c11);
            await Layout();
            var state = session.Snapshot();
            var actor = state["units"]!.AsArray().OfType<JsonObject>().Single(unit => unit["key"]?.GetValue<string>() == "campaign-tasha");
            var target = state["units"]!.AsArray().OfType<JsonObject>().Single(unit => unit["key"]?.GetValue<string>() == "west-ghost");
            var targetHit = TacticalHit.Unit(new(6, 10), target["id"]!.GetValue<int>());
            screen.SelectHit(TacticalHit.Unit(new(4, 8), actor["id"]!.GetValue<int>()));
            screen.SelectHit(TacticalHit.Ground(new(4, 10)));
            screen.SelectHit(targetHit);
            var sourcePoint = screen.Board.Projection.CellCenter(new(4, 10));
            var targetPoint = screen.Board.Projection.CellCenter(new(6, 10));
            var midpoint = BoardField((sourcePoint + targetPoint) / 2);
            var desired = obscured ? new Vector2(900, 105) : new Vector2(590, 360);
            var pointer = new Vector2(500, 300);
            GuiButton(MouseButton.Middle, true, pointer);
            CapturedMove(pointer + desired - midpoint);
            CapturedButton(MouseButton.Middle, false, pointer + desired - midpoint);
            var origin = world.Position;
            var zoom = world.Scale;
            screen.SelectHit(targetHit);
            Require(session.Revision == 1 && screen.IsPresenting,
                "The unchanged C11 player movement attack commits once through the real selection/session path.");
            Require(obscured ? world.Position != origin : world.Position == origin,
                "Player attack framing must reveal obstructed combat but preserve an already readable manual camera.");
            Require(world.Scale == zoom, "Nearby player combat needs no zoom change.");
            foreach (var point in new[] { sourcePoint, targetPoint })
            {
                var visible = BoardField(point);
                Require(visible.X >= 96 && visible.X <= map.Size.X - 96
                    && visible.Y >= 210 && visible.Y <= map.Size.Y - 214,
                    "Player attack endpoints must leave room for actors below the objective paper and above command trays.");
            }
            var committed = session.GetSnapshot().State.GetRawText();
            Settle();
            Require(session.GetSnapshot().State.GetRawText() == committed,
                "Camera presentation cannot alter the committed canonical combat state.");
        }
        screen.Size = oldSize;
    }

    private async Task CheckStationaryAttackFocus()
    {
        var c14 = PresentationJson.Load<JsonArray>("res://data/grayflag-campaign-levels.json").OfType<JsonObject>().Single(value => value["id"]!.GetValue<string>() == "c01-14");
        var fixture = PresentationJson.Load<JsonObject>("res://tests/native/c01-14-collision-forecast.json");
        var battle = engine.CreateBattle(c14);
        var prefix = fixture["prefix"]!.AsArray();
        for (var index = 0; index < 17; index++)
            battle.Dispatch(prefix[index]!.AsObject());
        Require(battle.StateHash == "74663d55", "Stationary attack witness starts from the unchanged lawful C14 prefix.");
        var saved = engine.SaveBattle(battle.Snapshot());
        var expected = battle.Dispatch(prefix[17]!.AsObject());
        Require(battle.StateHash == "fdd2d9da", "Stationary attack witness retains its exact canonical outcome.");
        var session = GrayFlagSession.FromSave(new(engine, presentation, new JsonArray()), saved);
        var oldSize = screen.Size;
        screen.Size = new Vector2(960, 640);
        Bind(session, c14);
        await Layout();
        for (var index = 0; index < 30; index++)
            Wheel(MouseButton.WheelUp, ctrl: true);
        screen._Process(0);
        Near(world.Scale, Vector2.One * (float)BattlefieldCamera.MaximumZoom, "Stationary attack fixture starts at maximum zoom.");
        GuiButton(MouseButton.Middle, true, new Vector2(300, 300));
        CapturedMove(new Vector2(-1200, -1200));
        CapturedButton(MouseButton.Middle, false, new Vector2(-1200, -1200));
        var beforeOrigin = world.Position;
        Require(session.AdvanceComputerStep() is { Committed: true }, "The normal C14 AI commits the recorded stationary attack.");
        Require(Empire.Core.Determinism.EcmaJson.Stringify(session.ActionLog.Single()) == Empire.Core.Determinism.EcmaJson.Stringify(prefix[17]), "Normal AI chooses prefix17, not a fixture-injected attack.");
        Require(session.Events.Select(Empire.Core.Determinism.EcmaJson.Stringify).SequenceEqual(expected.Events.Select(Empire.Core.Determinism.EcmaJson.Stringify)), "Camera acceptance preserves every canonical committed event.");
        Require(Empire.Core.Determinism.EcmaJson.Sha256(new JsonArray(session.Events.Select(value => (JsonNode)value.DeepClone()).ToArray())) == "d5f04e500465e0468e000480a9767964d27d05cf7fe87134e4b1113861468efe", "Stationary AI attack retains the fixed original ordered event SHA.");
        var canonical = session.GetSnapshot().State.GetRawText();
        screen.Refresh();
        Require(world.Position != beforeOrigin, "Offscreen stationary AI attack must move the camera before playback.");
        foreach (var cell in new[] { new Empire.Core.Geometry.Coord(7, 10), new Empire.Core.Geometry.Coord(6, 10) })
        {
            var point = BoardField(screen.Board.Projection.CellCenter(cell));
            Require(point.X >= 16 + 80 && point.X <= map.Size.X - 16 - 80 && point.Y >= 110 + 80 && point.Y <= map.Size.Y - 134 - 80,
                $"Stationary combat endpoint {cell} is visible with clip margin at 960x640 and high zoom: {point}, viewport {map.Size}.");
        }
        foreach (var id in new[] { 20, 7 })
        {
            var sprite = screen.Board.GetNode<Sprite2D>($"CanonicalProjection/Unit_{id}/AuthoredSprite");
            var rect = sprite.GetRect();
            foreach (var corner in new[] { rect.Position, rect.End, new Vector2(rect.Position.X, rect.End.Y), new Vector2(rect.End.X, rect.Position.Y) })
            {
                var point = BoardField(screen.Board.ToLocal(sprite.ToGlobal(corner)));
                Require(point.X >= 16 && point.X <= map.Size.X - 16 && point.Y >= 110 && point.Y <= map.Size.Y - 134,
                    $"Stationary combat actor {id} full sprite bounds fit safe viewport: {point}.");
            }
        }
        Settle();
        Require(session.GetSnapshot().State.GetRawText() == canonical, "Camera focus and playback do not change committed battle state.");
        screen.Size = oldSize;
    }

    private void Bind(ITacticalBattleSession session, JsonObject? scenario = null)
    {
        var boundLevel = scenario ?? level;
        var scene = scenario is null
            ? HistoricalPaintedC01Fixture.Scene
            : AuthoredScene.Load($"res://data/scenes/{boundLevel["id"]!.GetValue<string>()}.json");
        var rendering = BoardSceneRendering.Load(scene, boundLevel, engine.CreateState(boundLevel)["map"]!.AsObject());
        screen.BindSession(new(text, battleText, PortraitCatalogResources.Load(), session, new(AssetCatalog.Load(), EnvironmentCatalog.Load(),
            engine.Grids.Get("square4"), engine.Catalog, rendering.Plane)), boundLevel, scene);
        screen.ConfigureGround(rendering.Ground);
    }
    private async Task CheckObjectiveLocations()
    {
        var levels = PresentationJson.Load<JsonArray>("res://data/grayflag-campaign-levels.json").OfType<JsonObject>().ToArray();
        var originalSize = screen.Size;
        screen.Size = new Vector2(960, 640);
        foreach (var id in new[] { "c01-02", "c01-07", "c01-11", "c01-12", "c01-13", "c01-14", "c01-15", "c01-16" })
        {
            var scenario = levels.Single(value => value["id"]!.GetValue<string>() == id);
            var session = new GrayFlagSession(new(engine, presentation, new JsonArray()), scenario);
            Bind(session, scenario);
            await Layout();
            var hud = (TacticalHud)screen.FindChild("TacticalHud", true, false);
            var overlay = (BoardOverlay)screen.FindChild("LegalTargets", true, false);
            var rows = hud.Projection!.Sections.Single(section => section.Key == "objectives").Rows
                .Where(row => row.Intent?.Kind == TacticalHudIntentKind.FocusObjective).ToArray();
            Require(rows.Length == (id is "c01-07" or "c01-13" ? 2 : 1), "Only public active spatial objectives have locate controls.");
            var actor = session.GetTacticalQueries(0).Unit(session.GetTacticalQueries(0).Actors()[0])!;
            screen.SelectHit(TacticalHit.Unit(actor.At, actor.Id));
            await Layout();
            var before = session.GetSnapshot().State.GetRawText();
            var selection = screen.Selection;
            foreach (var row in rows)
            {
                var button = Buttons(hud).Single(value => value.GetMeta("hud_key", "").AsString() == "objectives/" + row.Key);
                Require(button.IsVisibleInTree() && new Rect2(Vector2.Zero, screen.Size).Encloses(button.GetGlobalRect()),
                    "Locate controls remain visible in the formal minimum viewport.");
                button.GrabFocus();
                foreach (var down in new[] { true, false })
                    GetViewport().PushInput(new InputEventKey { Keycode = Key.Enter, PhysicalKeycode = Key.Enter, Pressed = down }, true);
                await Layout();
                Require(overlay.ObjectiveCells.SequenceEqual(row.TargetCells!), "Native Enter locates the exact canonical task region.");
                Require(session.Revision == 0 && session.GetSnapshot().State.GetRawText() == before && screen.Selection == selection,
                    "Locating a task cannot change units, pending commands, events or canonical state.");
                var vertices = screen.Board.Projection.Triangles
                    .Where(triangle => row.TargetCells!.Any(cell => cell.X == triangle.Cell.X && cell.Y == triangle.Cell.Y))
                    .SelectMany(triangle => new[] { triangle.ProjectedA, triangle.ProjectedB, triangle.ProjectedC }).ToArray();
                var safeViewport = new Rect2(new Vector2(16, 110), screen.Size - new Vector2(32, 244));
                Require(vertices.Length > 0 && vertices.All(point => safeViewport.HasPoint(BoardField(point))),
                    "Every located task marker fits inside the camera safe viewport: " + id + "/" + row.Key);
                screen.Refresh();
                await Layout();
                Require(IsInstanceValid(button) && button.IsInsideTree() && button.HasFocus(),
                    "Equal detached target arrays retain the focused objective control during refresh.");
                button.EmitSignal(Button.SignalName.Pressed);
                await Layout();
                Require(overlay.ObjectiveCells.SequenceEqual(row.TargetCells!), "A read-only locate button remains repeatable.");
                screen.SetApplicationBusy(true);
                button.EmitSignal(Button.SignalName.Pressed);
                await Layout();
                Require(overlay.ObjectiveCells.Count == 0, "Busy interaction clears task markers and rejects pending locator actions.");
                screen.SetApplicationBusy(false);
                await Layout();
            }
            if (id == "c01-07")
            {
                screen._UnhandledKeyInput(new InputEventKey { Keycode = Key.Escape, Pressed = true });
                var granary = rows.Single(row => row.Key == "granary");
                Buttons(hud).Single(value => value.GetMeta("hud_key", "").AsString() == "objectives/granary")
                    .EmitSignal(BaseButton.SignalName.Pressed);
                await Layout();
                var cell = granary.TargetCells!.Single();
                var contact = screen.Board.Projection.CellCenter(new(cell.X, cell.Y));
                Require(screen.Board.Pick(contact) == TacticalHit.Ground(cell),
                    "The actual painted C07 objective contact is exposed site ground, not its facade.");
                var point = BoardField(contact);
                GuiButton(MouseButton.Left, true, point);
                CapturedButton(MouseButton.Left, false, point);
                await Layout();
                Require(screen.Selection is { Kind: TacticalSelectionKind.Site } && screen.Selection.Destination == cell,
                    "Clicking the located C07 ground cell pins the site without hunting for a separate facade hitbox.");
                map.EmitSignal(Control.SignalName.GuiInput, new InputEventMouseMotion { Position = map.Size + Vector2.One });
                await Layout();
                Require(hud.Projection!.Sections.Any(section => section.Key == "site")
                    && hud.Projection.DossierSubject == TacticalHit.Ground(cell),
                    "Moving from objective ground to its dossier preserves the selected site facts.");
                ((Button)hud.FindChild("DossierButton", true, false)).EmitSignal(BaseButton.SignalName.Pressed);
                await Layout();
                Require(((PopupPanel)hud.FindChild("UnitDossier", true, false)).Visible
                    && session.GetSnapshot().State.GetRawText() == before && session.Revision == 0,
                    "The real objective-ground-to-dossier flow reads ownership and capabilities without a command.");
                ((Button)hud.FindChild("DossierClose", true, false)).EmitSignal(BaseButton.SignalName.Pressed);
                await Layout();
            }
            var oldButton = Buttons(hud).First(value => value.GetMeta("hud_key", "").AsString().StartsWith("objectives/")
                && value.GetMeta("hud_key", "").AsString() != "objectives/disclosure");
            oldButton.EmitSignal(Button.SignalName.Pressed);
            Bind(new GrayFlagSession(new(engine, presentation, new JsonArray()), level));
            await Layout();
            Require(overlay.ObjectiveCells.Count == 0, "Rebinding drops a deferred old-level objective location.");

            var state = session.Snapshot();
            var owner = state["players"]!.AsArray().OfType<JsonObject>().First(value => value["controller"]!.GetValue<string>() == "human");
            var targetObjective = rows[0].Key.StartsWith("failure:", StringComparison.Ordinal) ? rows[0].Key[8..] : rows[0].Key;
            foreach (var hidden in new[] { "primary", targetObjective })
            {
                var fixture = state.DeepClone().AsObject();
                var player = fixture["players"]!.AsArray().OfType<JsonObject>().Single(value => value["id"]!.GetValue<int>() == owner["id"]!.GetValue<int>());
                player["objectiveStates"]![hidden]!["hidden"] = true;
                var concealed = GrayFlagSession.FromSave(new(engine, presentation, new JsonArray()), engine.SaveBattle(fixture));
                var projection = concealed.ProjectHud(new(0, 0), new(), null, null, false);
                var targets = projection.Sections.Where(section => section.Key == "objectives").SelectMany(section => section.Rows)
                    .Where(row => row.TargetCells is { Count: > 0 }).ToArray();
                Require(hidden == "primary" ? targets.Length == 0 : targets.All(row => row.Key != hidden && row.Key != "failure:" + hidden),
                    "A hidden objective or parent never exposes spatial targets through HUD rows.");
            }
        }
        screen.Size = originalSize;
        await Layout();
    }

    private async Task Layout()
    {
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    private Vector2 SafeCenter() => new(map.Size.X / 2, (110 + map.Size.Y - 134) / 2);

    private async Task CheckOverlayViewport()
    {
        var originalSize = screen.Size;
        foreach (var size in new[] { new Vector2(960, 640), new Vector2(1180, 812) })
        {
            screen.Size = size;
            await Layout();
            var session = new GrayFlagSession(new(engine, presentation, new JsonArray()), level);
            Bind(session);
            Near(map.Position, Vector2.Zero, "Overlay HUD does not offset the map origin");
            Near(map.Size, size, "Overlay HUD leaves the entire window available to the painted map");
            GuiButton(MouseButton.Middle, true, new Vector2(400, 300));
            CapturedMove(new Vector2(10000, 10000));
            CapturedButton(MouseButton.Middle, false, new Vector2(10000, 10000));
            Near(world.Position - new Vector2(74, 62) * world.Scale, new Vector2(16, 110),
                "Top/left safe insets apply exactly once, independently of authored scene margins");
            GuiButton(MouseButton.Middle, true, new Vector2(400, 300));
            CapturedMove(new Vector2(-10000, -10000));
            CapturedButton(MouseButton.Middle, false, new Vector2(-10000, -10000));
            Near(world.Position + (screen.Board.FieldSize + new Vector2(74, 74)) * world.Scale,
                size - new Vector2(16, 134), "Bottom/right safe insets apply exactly once at the pan limit");
            screen._UnhandledKeyInput(new InputEventKey { Keycode = Key.Space, Pressed = true });
            Require(screen.SelectedUnitId is not null, "Keyboard cycling selects an actual actor from an offscreen camera");
            var actor = session.GetTacticalQueries(0).Unit(screen.SelectedUnitId!.Value)!;
            var point = BoardField(screen.Board.Projection.CellCenter(new(actor.At.X, actor.At.Y)));
            var safe = new Rect2(new Vector2(16, 110), size - new Vector2(32, 244));
            Require(safe.HasPoint(point), $"Cycling reveals selected actor inside the unobscured safe rectangle at {size}: {point}");
            Require(session.Revision == 0, "Layout, pan and focus cannot advance battle state");
        }
        screen.Size = originalSize;
        await Layout();
        Bind(new GrayFlagSession(new(engine, presentation, new JsonArray()), level));
    }

    private void CheckZoomLimits()
    {
        var session = new GrayFlagSession(new(engine, presentation, new JsonArray()), level);
        Bind(session);
        var before = session.GetSnapshot().State.GetRawText();
        var zoomOut = Buttons(screen).Single(button => button.Name == "ZoomOut");
        var zoomIn = Buttons(screen).Single(button => button.Name == "ZoomIn");
        screen._Process(0);
        Require(!zoomOut.Disabled && !zoomIn.Disabled, "Initial zoom offers both directions.");
        for (var i = 0; i < 30; i++)
            Wheel(MouseButton.WheelDown, ctrl: true);
        screen._Process(0);
        Near(world.Scale, Vector2.One * (float)BattlefieldCamera.MinimumZoom, "Wheel reaches the minimum zoom");
        Require(zoomOut.Disabled && !zoomIn.Disabled, "Minimum zoom disables only zoom out in the same presentation frame.");
        zoomIn.EmitSignal(Button.SignalName.Pressed);
        screen._Process(0);
        Require(!zoomOut.Disabled && !zoomIn.Disabled && world.Scale.X > BattlefieldCamera.MinimumZoom,
            "The opposite button leaves the limit and restores both directions.");
        for (var i = 0; i < 30; i++)
            Wheel(MouseButton.WheelUp, ctrl: true);
        screen._Process(0);
        Near(world.Scale, Vector2.One * (float)BattlefieldCamera.MaximumZoom, "Wheel reaches the maximum zoom");
        Require(!zoomOut.Disabled && zoomIn.Disabled, "Maximum zoom disables only zoom in in the same presentation frame.");
        screen.SetApplicationBusy(true);
        screen._Process(0);
        Require(zoomOut.Disabled && zoomIn.Disabled, "Application busy still disables both zoom controls.");
        screen.SetApplicationBusy(false);
        screen._Process(0);
        Require(!zoomOut.Disabled && zoomIn.Disabled, "Leaving busy preserves the actual zoom boundary.");
        zoomOut.EmitSignal(Button.SignalName.Pressed);
        screen._Process(0);
        Require(!zoomOut.Disabled && !zoomIn.Disabled && world.Scale.X < BattlefieldCamera.MaximumZoom,
            "Zoom out restores both directions after leaving the upper limit.");
        Require(session.Revision == 0 && session.GetSnapshot().State.GetRawText() == before,
            "Zoom control availability never changes battle state.");
        Bind(new GrayFlagSession(new(engine, presentation, new JsonArray()), level));
        screen._Process(0);
        Require(!zoomOut.Disabled && !zoomIn.Disabled, "Rebinding restores initial camera availability.");
    }

    private void CheckHeldPointerProjection()
    {
        var originalSize = screen.Size;
        foreach (var button in new[] { MouseButton.Left, MouseButton.Middle })
        {
            var session = new GrayFlagSession(new(engine, presentation, new JsonArray()), level);
            Bind(session);
            var before = session.GetSnapshot().State.GetRawText();
            var hud = (TacticalHud)screen.FindChild("TacticalHud", true, false);
            var start = BoardField(ActorPoint());
            map.EmitSignal(Control.SignalName.GuiInput, new InputEventMouseMotion { Position = start });
            var hovered = hud.Projection;
            Require(hovered!.Sections.Any(section => section.Key == "tile"), "Held-pointer fixture begins over a real actor pixel.");
            GuiButton(button, true, start);
            CapturedMove(start + new Vector2(2, 0));
            screen._Input(new InputEventMouseButton
            {
                ButtonIndex = MouseButton.WheelUp,
                Pressed = true,
                CtrlPressed = true,
                Position = Global(start + new Vector2(2, 0))
            });
            screen._Process(0);
            Require(world.Scale.X > 1.25f, "The held wheel event must actually change camera zoom.");
            Require(ReferenceEquals(hud.Projection, hovered),
                "Held sub-threshold pointer suppresses hover reprojection even when wheel zoom changes the camera.");
            CapturedMove(start + new Vector2(20, 0));
            void NoHover(string context) => Require(!hud.Projection!.Sections.Any(section => section.Key == "tile")
                && screen.Selection?.PreviewTarget is null, context);
            NoHover("Dragging clears the cursor instead of immediately repicking the actor beneath the panning pointer.");
            screen.Refresh();
            NoHover("A snapshot refresh cannot restore pointer hover while the camera gesture remains held.");
            CapturedMove(start + new Vector2(40, 0));
            NoHover("Continued held pan keeps terrain and target hover suppressed.");
            var resized = screen.Size + new Vector2(20, 10);
            screen.Size = resized;
            NoHover("Resize during a held camera gesture does not revive pointer hover.");
            CapturedButton(button, false, start + new Vector2(40, 0));
            NoHover("Releasing a drag does not turn it into a tactical click or a new hover event.");
            Require(session.GetSnapshot().State.GetRawText() == before && session.Revision == 0 && screen.SelectedUnitId is null,
                "The complete held pan/zoom/refresh/release sequence leaves battle state and selection unchanged.");
            var fresh = BoardField(ActorPoint());
            map.EmitSignal(Control.SignalName.GuiInput, new InputEventMouseMotion { Position = fresh });
            Require(hud.Projection!.Sections.FirstOrDefault(section => section.Key == "tile")?.Rows.First().Label == "10, 15",
                "Fresh pointer motion after release resumes inspection from the current camera transform.");
        }
        screen.Size = originalSize;
        Bind(new GrayFlagSession(new(engine, presentation, new JsonArray()), level));
    }

    private void CheckInitialAndGestures()
    {
        Require(map.Size.X > 0 && map.Size.Y > 0, "Usable native map viewport is laid out");
        Near(world.Scale, Vector2.One * 1.25f, "Initial screen scale is source zoom, not fit-to-panel");
        Require(screen.Board.Scale == Vector2.One, "Only the screen world owns camera scaling");
        screen.SelectHit(TacticalHit.Unit(new BoardCell(10, 15), 2));
        Require(screen.SelectedUnitId == 2, "Fixture actor is the real Torren unit");
        GuiButton(MouseButton.Right, true, new Vector2(-1000, -1000));
        Require(screen.SelectedUnitId == 2, "Right press outside the field must not cancel selection");
        var at = BoardField(ActorPoint());
        Require(new Rect2(Vector2.Zero, map.Size).HasPoint(at), $"Gesture fixture actor must be inside the map viewport: {at}, size {map.Size}, screen {screen.Size}, viewport {GetViewport().GetVisibleRect().Size}, world {world.Position}.");
        GuiButton(MouseButton.Right, true, at);
        Require(screen.SelectedUnitId is null, "Right press on a valid field cell cancels immediately");
        GuiButton(MouseButton.Left, true, at);
        Require(screen.SelectedUnitId is null, "Primary down does not select");
        CapturedButton(MouseButton.Left, false, at);
        Require(screen.SelectedUnitId == 2, "Matching primary release selects through current projection");
        GuiButton(MouseButton.Right, true, at);
        GuiButton(MouseButton.Left, true, at);
        CapturedMove(at + new Vector2(-6, 0));
        CapturedButton(MouseButton.Left, false, at + new Vector2(-6, 0));
        Require(screen.SelectedUnitId is null, "Exactly six pixels starts a drag rather than selecting");
        var before = world.Position;
        GuiButton(MouseButton.Middle, true, new Vector2(250, 200));
        CapturedMove(new Vector2(150, 150));
        CapturedButton(MouseButton.Middle, false, new Vector2(150, 150));
        Near(world.Position, before + new Vector2(-100, -50), "Middle drag pans in screen pixels without scale multiplication");
        Require(screen.SelectedUnitId is null, "Middle release never selects");
        GuiButton(MouseButton.Middle, true, new Vector2(100, 100));
        CapturedMove(new Vector2(-10000, -10000));
        CapturedButton(MouseButton.Middle, false, new Vector2(-10000, -10000));
        Near(world.Position + (screen.Board.FieldSize + new Vector2(74, 74)) * world.Scale,
            map.Size - new Vector2(16, 134), "A captured drag reaches the right and bottom safe edges with overlay padding applied once");
        var edge = world.Position;
        CapturedMove(new Vector2(500, 500));
        Near(world.Position, edge, "Release outside the panel ends the captured gesture");
    }

    private void CheckZoomAndResize()
    {
        Bind(new GrayFlagSession(new(engine, presentation, new JsonArray()), level));
        GuiButton(MouseButton.Middle, true, new Vector2(250, 200));
        CapturedMove(new Vector2(150, 150));
        CapturedButton(MouseButton.Middle, false, new Vector2(150, 150));
        var scroll = new Vector2(74, 62) * world.Scale - world.Position;
        map.Size += new Vector2(20, 10);
        Near(new Vector2(74, 62) * world.Scale - world.Position, scroll, "Resize preserves scroll pixels");
        Near(world.Scale, Vector2.One * 1.25f, "Resize preserves readable zoom");
        var center = (SafeCenter() - world.Position) / world.Scale;
        Wheel(MouseButton.WheelUp, ctrl: true, factor: 10);
        Wheel(MouseButton.WheelUp, meta: true, factor: .01f);
        Near(world.Scale, Vector2.One * 1.25f, "Wheel deltas wait for a presentation frame");
        screen._Process(0);
        Near(world.Scale, Vector2.One * 1.45f, "Ctrl and Meta each contribute one source notch regardless of magnitude");
        Near((SafeCenter() - world.Position) / world.Scale, center, "Wheel zoom anchors the unobscured viewport center, not pointer location");
        ((Button)screen.FindChild("ZoomIn", true, false)).EmitSignal(Button.SignalName.Pressed);
        screen._Process(0);
        Near(world.Scale, Vector2.One * 1.6f, "Source plus button contributes 0.15 through the same frame path");
        ((Button)screen.FindChild("ZoomOut", true, false)).EmitSignal(Button.SignalName.Pressed);
        screen._Process(0);
        Near(world.Scale, Vector2.One * 1.45f, "Source minus button contributes -0.15");
        var chosenPosition = world.Position;
        GuiButton(MouseButton.Middle, true, new Vector2(250, 200));
        CapturedMove(new Vector2(-100000, -100000));
        CapturedButton(MouseButton.Middle, false, new Vector2(-100000, -100000));
        var edgePosition = world.Position;
        screen.Hide();
        map.Size += new Vector2(20, 10);
        Near(world.Position, edgePosition + new Vector2(20, 10), "An initialized hidden camera clamps its far edge to the resized viewport immediately");
        var hiddenPosition = world.Position;
        screen.Show();
        Near(world.Position, hiddenPosition, "Showing an initialized camera must not reset its chosen framing");
        Near(world.Scale, Vector2.One * 1.45f, "Hide/show preserves the player's zoom");
        GuiButton(MouseButton.Middle, true, new Vector2(250, 200));
        var restoredPointer = new Vector2(250, 200) + chosenPosition - world.Position;
        CapturedMove(restoredPointer);
        CapturedButton(MouseButton.Middle, false, restoredPointer);
        Near(world.Position, chosenPosition, "Camera remains pannable after hide/show");
        var before = world.Position;
        Wheel(MouseButton.WheelDown);
        Near(world.Position, before + new Vector2(0, -32), "Native ordinary wheel scrolls one tile-sized screen notch");
        Wheel(MouseButton.WheelRight);
        Near(world.Position, before + new Vector2(-32, -32), "Horizontal wheel scrolls horizontally");
        for (var i = 0; i < 30; i++)
            Wheel(MouseButton.WheelUp, ctrl: true);
        screen._Process(0);
        Near(world.Scale, Vector2.One * 2.2f, "Maximum zoom clamp");
        for (var i = 0; i < 40; i++)
            Wheel(MouseButton.WheelDown, ctrl: true);
        screen._Process(0);
        Near(world.Scale, Vector2.One * .5f, "Minimum zoom clamp");
    }

    private Vector2 ActorPoint() => ActorPoint(2, new BoardCell(10, 15));

    private Vector2 ActorPoint(int id, BoardCell at)
    {
        var actor = screen.Board.GetNode<Node2D>($"CanonicalProjection/Unit_{id}");
        var sprite = actor.GetNode<Sprite2D>("AuthoredSprite");
        var rect = sprite.GetRect();
        for (var y = rect.Position.Y + .5f; y < rect.End.Y; y += 1)
            for (var x = rect.Position.X + .5f; x < rect.End.X; x += 1)
            {
                var local = new Vector2(x, y);
                var point = screen.Board.ToLocal(sprite.ToGlobal(local));
                if (sprite.IsPixelOpaque(local) && screen.Board.Pick(point) == TacticalHit.Unit(at, id))
                    return point;
            }
        throw new InvalidOperationException($"Native pointer fixture needs an actual visible body pixel for Unit {id} at {at}.");
    }

    private async Task CheckForecastHandoff()
    {
        var originalWindowSize = GetWindow().Size;
        GetWindow().Size = new Vector2I(960, 640);
        await Layout();
        // Detached interaction fixture: position one real enemy beside Torren, never a played battle.
        var initial = new GrayFlagSession(new(engine, presentation, new JsonArray()), level);
        var state = initial.Snapshot();
        var queries = initial.GetTacticalQueries(0);
        var origin = queries.Unit(2)!.At;
        var neighbor = queries.MoveStops(2).First(at => Math.Abs(at.X - origin.X) + Math.Abs(at.Y - origin.Y) == 1
            && !state["units"]!.AsArray().OfType<JsonObject>().Any(unit => unit["x"]!.GetValue<int>() == at.X && unit["y"]!.GetValue<int>() == at.Y));
        var enemy = state["units"]!.AsArray().OfType<JsonObject>().First(unit => unit["owner"]!.GetValue<int>() == 2);
        var enemyId = enemy["id"]!.GetValue<int>();
        enemy["x"] = neighbor.X;
        enemy["y"] = neighbor.Y;
        var session = GrayFlagSession.FromSave(new(engine, presentation, new JsonArray()), engine.SaveBattle(state));
        var viewport = GetViewport();
        void Motion(Vector2 point) => viewport.PushInput(new InputEventMouseMotion { Position = point, GlobalPosition = point }, true);
        async Task Arm()
        {
            Bind(session);
            await Layout();
            screen.SelectHit(TacticalHit.Unit(origin, 2));
            screen.SelectHit(TacticalHit.Unit(neighbor, enemyId));
            Require(screen.Selection?.Kind == TacticalSelectionKind.Target, $"Adjacent-enemy fixture exposes an ordinary attack target selection: kind={screen.Selection?.Kind}, origin={origin}, neighbor={neighbor}, commands={string.Join(",", session.GetTacticalQueries(0).CommandsAt(2, origin).Select(command => command.Key + "/" + string.Join(";", command.Targets)))}.");
            await Layout();
            viewport.NotifyMouseExited();
            viewport.NotifyMouseEntered();
            Motion(world.Position + ActorPoint(enemyId, neighbor) * world.Scale);
            await Layout();
            Require(((TacticalHud)screen.FindChild("TacticalHud", true, false)).Projection!.Sections.Any(section => section.Key == "forecast"),
                $"A real visible enemy pixel must produce the current canonical forecast: point={world.Position + ActorPoint(enemyId, neighbor) * world.Scale}, hovered={viewport.GuiGetHoveredControl()?.Name}, size={screen.Size}, window={GetWindow().Size}, selection={screen.Selection?.Kind}, sections={string.Join(",", ((TacticalHud)screen.FindChild("TacticalHud", true, false)).Projection!.Sections.Select(section => section.Key))}.");
        }
        foreach (var button in new[] { MouseButton.Left, MouseButton.Middle })
        {
            await Arm();
            var draggingHud = (TacticalHud)screen.FindChild("TacticalHud", true, false);
            var start = BoardField(ActorPoint(enemyId, neighbor));
            GuiButton(button, true, start);
            CapturedMove(start + new Vector2(20, 0));
            Require(screen.Selection?.Kind == TacticalSelectionKind.Target && screen.Selection.PreviewTarget is null
                && !draggingHud.Projection!.Sections.Any(section => section.Key == "forecast"),
                "Panning an armed attack clears its forecast without canceling the selected attack mode.");
            screen.Refresh();
            Require(screen.Selection?.PreviewTarget is null && !draggingHud.Projection!.Sections.Any(section => section.Key == "forecast"),
                "Refreshing an armed attack during drag cannot revive the enemy preview under the held pointer.");
            // Capture must still finish after crossing the overlapping HUD or the viewport boundary.
            var tray = (Control)draggingHud.FindChild("OrderTray", false, false);
            var release = button == MouseButton.Left ? tray.GetGlobalRect().GetCenter() : new Vector2(-30, -30);
            Require(tray.MouseFilter == Control.MouseFilterEnum.Stop && (button != MouseButton.Left
                || new Rect2(Vector2.Zero, map.Size).HasPoint(release)), "HUD release fixture lies on the real overlapping input-blocking order tray.");
            CapturedMove(release);
            CapturedButton(button, false, release);
            Require(session.Revision == 0 && screen.Selection?.Kind == TacticalSelectionKind.Target && screen.Selection.PreviewTarget is null,
                "HUD/outside release ends the camera drag without firing the selected attack.");
        }
        await Arm();
        var hud = (TacticalHud)screen.FindChild("TacticalHud", true, false);
        var ground = session.GetTacticalQueries(0).InteractiveCells.First(at => at != origin && at != neighbor
            && !state["units"]!.AsArray().OfType<JsonObject>().Any(unit => unit["x"]!.GetValue<int>() == at.X && unit["y"]!.GetValue<int>() == at.Y)
            && screen.Board.Pick(screen.Board.Projection.CellContact(new(at.X, at.Y))) == TacticalHit.Ground(at)
            && new Rect2(new Vector2(350, 180), new Vector2(300, 200)).HasPoint(world.Position + screen.Board.Projection.CellContact(new(at.X, at.Y)) * world.Scale));
        Motion(world.Position + screen.Board.Projection.CellContact(new(ground.X, ground.Y)) * world.Scale);
        await Layout();
        Require(hud.Projection!.Sections.Any(section => section.Key == "forecast") && screen.Selection?.PreviewTarget?.UnitId == enemyId,
            "Crossing ordinary map ground on the way to HUD preserves the explicit target preview, independently of the activation cursor.");
        Require(hud.Projection!.Hint == text.Format("ui.hud.selection.preview_held"), "Pinned preview guidance never promises Enter on a non-target cursor.");
        screen._UnhandledKeyInput(new InputEventKey { Keycode = Key.Enter, Pressed = true });
        Require(session.Revision == 0, "Retained preview cannot turn Enter on a non-target ground cursor into a combat order.");
        await Layout();
        var detail = (Button)hud.FindChild("ForecastDetailsButton", true, false);
        var point = detail.GetGlobalRect().GetCenter();
        Motion(point);
        await Layout();
        Require(hud.Projection!.Sections.Any(section => section.Key == "forecast") && detail.IsInsideTree(),
            $"Actual map-to-HUD pointer transfer preserves the controller's valid preview target and its live details control: preview={screen.Selection?.PreviewTarget}, forecast={hud.Projection!.Sections.Any(section => section.Key == "forecast")}, buttonAlive={GodotObject.IsInstanceValid(detail) && detail.IsInsideTree()}, hovered={viewport.GuiGetHoveredControl()?.Name}.");
        screen.ShowFeedback("待保留的拒绝原因");
        var retainedFeedback = (Label)screen.FindChild("BattleFeedback", true, false);
        var feedbackSurface = (Control)screen.FindChild("FeedbackPanel", true, false);
        Require(feedbackSurface.Visible, "The refusal is visible before opening a dossier.");
        viewport.PushInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, Position = point, GlobalPosition = point }, true);
        viewport.PushInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false, Position = point, GlobalPosition = point }, true);
        await Layout();
        var popup = (PopupPanel)hud.FindChild("UnitDossier", true, false);
        Require(popup.Visible && hud.Projection!.Sections.Any(section => section.Key == "forecast-details") && session.Revision == 0,
            $"Clicking actual forecast details opens the latest projected facts without committing combat: popup={popup.Visible}, details={hud.Projection!.Sections.Any(section => section.Key == "forecast-details")}, revision={session.Revision}, preview={screen.Selection?.PreviewTarget}, hovered={viewport.GuiGetHoveredControl()?.Name}.");
        Require(!feedbackSurface.Visible && retainedFeedback.Text == "待保留的拒绝原因",
            "A dossier suppresses only competing feedback presentation, never its retained reason.");
        screen.ShowFeedback("弹层期间更新的拒绝原因");
        Require(!feedbackSurface.Visible && retainedFeedback.Text == "弹层期间更新的拒绝原因",
            "New feedback while a dossier is open remains retained and non-overlapping.");
        var close = (Button)hud.FindChild("DossierClose", true, false);
        Require(close.IsVisibleInTree() && close.Text == text.Format("ui.common.close") + "  Esc"
            && new Rect2(Vector2.Zero, popup.Size).Encloses(close.GetGlobalRect()), "The dossier has an explicit localized close affordance inside its bounds.");
        // Native pointer/focus transfer and a fast close can share one dispatch.
        screen._Notification((int)NotificationWMWindowFocusOut);
        close.EmitSignal(Button.SignalName.Pressed);
        await Layout();
        Require(feedbackSurface.Visible && retainedFeedback.Text == "弹层期间更新的拒绝原因", "Closing a dossier restores the latest retained feedback without replaying an event.");
        Require(!popup.Visible && hud.Projection!.Sections.Any(section => section.Key == "forecast")
            && GetViewport().GuiGetFocusOwner()?.Name == "ForecastDetailsButton" && session.Revision == 0,
            "Visible close returns focus to the current forecast entry and preserves prediction without executing combat.");
        ((Button)hud.FindChild("ForecastDetailsButton", true, false)).EmitSignal(Button.SignalName.Pressed);
        await Layout();
        Require(popup.Visible, "The current details entry reopens after explicit close.");
        viewport.PushInput(new InputEventKey { Keycode = Key.Escape, Pressed = true });
        viewport.PushInput(new InputEventKey { Keycode = Key.Escape, Pressed = false });
        await Layout();
        Require(!popup.Visible && hud.Projection!.Sections.Any(section => section.Key == "forecast") && session.Revision == 0,
            "Native Esc closes only the dossier and retains the active forecast.");
        GetWindow().EmitSignal(Window.SignalName.MouseExited);
        await Layout();
        Require(!hud.Projection!.Sections.Any(section => section.Key == "forecast"), "HUD-to-window-out also clears the preview; it cannot wait for a second map exit.");
        await Arm();
        screen._Notification((int)NotificationWMWindowFocusOut);
        await Layout();
        Require(!hud.Projection!.Sections.Any(section => section.Key == "forecast"), "Window focus loss still clears the preview.");
        await Arm();
        map.EmitSignal(Control.SignalName.GuiInput, new InputEventMouseMotion { Position = new Vector2(-5000, -5000) });
        Require(!hud.Projection!.Sections.Any(section => section.Key == "forecast"), "Invalid map positions are not treated as HUD input handoff.");
        screen.SelectHit(TacticalHit.Ground(ground));
        var feedback = (Label)screen.FindChild("BattleFeedback", true, false);
        Require(feedback.Visible && ((Control)screen.FindChild("FeedbackPanel", true, false)).Visible, "A refused target has readable material-backed feedback.");
        screen._UnhandledKeyInput(new InputEventKey { Keycode = Key.Escape, Pressed = true });
        Require(!feedback.Visible && !((Control)screen.FindChild("FeedbackPanel", true, false)).Visible && screen.Selection?.PreviewTarget is null,
            "Successful cancel/new selection clears stale refusal feedback before any battle command.");
        await Arm();
        Bind(initial);
        Require(!hud.Projection!.Sections.Any(section => section.Key == "forecast") && session.Revision == 0,
            "Rebinding clears target preview and every pointer-only probe leaves canonical state unchanged.");
        GetWindow().Size = originalWindowSize;
        await Layout();
    }

    private void CheckStationaryPointerFocus()
    {
        string? HoveredCell()
        {
            var hud = (TacticalHud)screen.FindChild("TacticalHud", true, false);
            return hud.Projection!.Sections.FirstOrDefault(section => section.Key == "tile")?.Rows.First().Label;
        }
        foreach (var zoom in new[] { false, true })
        {
            var session = new GrayFlagSession(new(engine, presentation, new JsonArray()), level);
            Bind(session);
            var pointer = world.Position + ActorPoint() * world.Scale;
            Require(new Rect2(Vector2.Zero, map.Size).HasPoint(pointer), "Stationary pointer starts on the actual map viewport.");
            map.EmitSignal(Control.SignalName.GuiInput, new InputEventMouseMotion { Position = pointer });
            Require(HoveredCell() == "10, 15", "Initial pointer focus must resolve the visible Unit hit before camera motion.");
            var before = world.Position;
            for (var step = 0; step < (zoom ? 8 : 3); step++)
                map.EmitSignal(Control.SignalName.GuiInput, new InputEventMouseButton
                {
                    ButtonIndex = zoom ? MouseButton.WheelUp : MouseButton.WheelDown,
                    Pressed = true,
                    CtrlPressed = zoom,
                    Position = pointer
                });
            screen._Process(0);
            var now = screen.Board.Pick((pointer - world.Position) / world.Scale);
            Require(world.Position != before && now != TacticalHit.Unit(new(10, 15), 2),
                "Pan/zoom must actually move a different rendered subject beneath the stationary pointer.");
            Require(HoveredCell() == (now is { } hit ? $"{hit.Cell.X}, {hit.Cell.Y}" : null),
                "Camera transforms must repick the exact remembered pointer without another mouse-motion event.");
            screen._UnhandledKeyInput(new InputEventKey { Keycode = Key.Enter, Pressed = true });
            Require(screen.SelectedUnitId != 2 && session.Revision == 0,
                "Enter after stationary-pointer pan/zoom must not activate the Unit identity from the old camera projection.");
            if (now is { Kind: TacticalHitKind.Unit, UnitId: { } id } && session.GetTacticalQueries(0).Unit(id) is { CanAct: true })
                Require(screen.SelectedUnitId == id, "Enter must activate the newly visible actionable Unit subject, not discard pointer focus.");
        }

        var keyboardSession = new GrayFlagSession(new(engine, presentation, new JsonArray()), level);
        Bind(keyboardSession);
        var stationary = world.Position + ActorPoint() * world.Scale;
        map.EmitSignal(Control.SignalName.GuiInput, new InputEventMouseMotion { Position = stationary });
        var originalCamera = world.Position;
        for (var step = 0; step < 18; step++)
            screen._UnhandledKeyInput(new InputEventKey { Keycode = Key.Right, Pressed = true });
        Require(world.Position != originalCamera && HoveredCell() == "28, 15",
            "Keyboard navigation must retain its explicit focused ground cell when Reveal pans the camera.");
        var underneath = screen.Board.Pick((stationary - world.Position) / world.Scale);
        Require(underneath?.Cell != new BoardCell(28, 15), "Keyboard reveal must exercise a pointer position distinct from the keyboard focus.");
        screen._UnhandledKeyInput(new InputEventKey { Keycode = Key.Enter, Pressed = true });
        Require(screen.SelectedUnitId is null && keyboardSession.Revision == 0 && HoveredCell() == "28, 15",
            "Enter after keyboard Reveal must preserve keyboard Ground intent rather than repick the obsolete physical pointer.");

        var cycleSession = new GrayFlagSession(new(engine, presentation, new JsonArray()), level);
        Bind(cycleSession);
        var oldPointer = world.Position + ActorPoint() * world.Scale;
        map.EmitSignal(Control.SignalName.GuiInput, new InputEventMouseMotion { Position = oldPointer });
        var queries = cycleSession.GetTacticalQueries(0);
        var firstActor = queries.Actors().First();
        var focusAt = queries.Unit(firstActor)!.At;
        screen._UnhandledKeyInput(new InputEventKey { Keycode = Key.Space, Pressed = true });
        Require(screen.SelectedUnitId == firstActor && HoveredCell() == $"{focusAt.X}, {focusAt.Y}" && cycleSession.Revision == 0,
            "Cycling must transfer cursor ownership to the selected actor before its camera reveal can repick an old pointer.");
        screen._UnhandledKeyInput(new InputEventKey { Keycode = Key.Enter, Pressed = true });
        Require(screen.Selection is { Kind: TacticalSelectionKind.Destination } preview && preview.Destination == focusAt
            && cycleSession.Revision == 0,
            "Enter after cycling previews that actor's own cell, without committing wait or activating an obsolete pointer target.");
    }

    private void CheckCancellation()
    {
        Bind(new GrayFlagSession(new(engine, presentation, new JsonArray()), level));
        var at = BoardField(ActorPoint());
        GuiButton(MouseButton.Left, true, at);
        screen._Notification((int)Node.NotificationWMWindowFocusOut);
        GuiButton(MouseButton.Left, false, at);
        Require(screen.SelectedUnitId is null, "Window focus loss cancels a pending click");
        GuiButton(MouseButton.Left, true, at);
        Bind(new GrayFlagSession(new(engine, presentation, new JsonArray()), level));
        GuiButton(MouseButton.Left, false, at);
        Require(screen.SelectedUnitId is null, "Session rebind cancels a pending click");
        Near(world.Scale, Vector2.One * 1.25f, "A new binding starts at the source initial zoom");
        GuiButton(MouseButton.Left, true, at);
        screen._Input(new InputEventMouseButton { Position = Global(at), ButtonIndex = MouseButton.Left, Canceled = true });
        GuiButton(MouseButton.Left, false, at);
        Require(screen.SelectedUnitId is null, "Native canceled mouse release never selects");
        var beforeTouch = world.Position;
        map.EmitSignal(Control.SignalName.GuiInput, new InputEventScreenTouch { Index = 0, Pressed = true, Position = at });
        map.EmitSignal(Control.SignalName.GuiInput, new InputEventScreenTouch { Index = 1, Pressed = true, Position = at });
        screen._Input(new InputEventScreenDrag { Index = 1, Position = Global(at + new Vector2(100, 100)) });
        screen._Input(new InputEventScreenTouch { Index = 1, Pressed = false, Position = Global(at) });
        Near(world.Position, beforeTouch, "A secondary touch cannot move or release the primary gesture");
        screen._Input(new InputEventScreenTouch { Index = 0, Pressed = false, Position = Global(at) });
        Require(screen.SelectedUnitId == 2, "Primary touch release selects using the same camera projection");
        GuiButton(MouseButton.Right, true, at);
        map.EmitSignal(Control.SignalName.GuiInput, new InputEventScreenTouch { Index = 0, Pressed = true, Position = at });
        screen._Input(new InputEventScreenTouch { Index = 0, Canceled = true, Position = Global(at) });
        map.EmitSignal(Control.SignalName.GuiInput, new InputEventScreenTouch { Index = 0, Pressed = false, Position = at });
        Require(screen.SelectedUnitId is null, "Canceled touch cannot become a later click");
    }

    private void CheckOutsideTerrain()
    {
        var session = new GrayFlagSession(new(engine, presentation, new JsonArray()), level);
        var snapshot = session.GetSnapshot();
        var state = JsonNode.Parse(snapshot.State.GetRawText())!.AsObject();
        state["map"]!["tiles"]![0] = "c01.outside";
        var outside = GrayFlagSession.FromSave(new(engine, presentation, new JsonArray()), engine.SaveBattle(state));
        Bind(outside);
        var materials = WorldMaterialsManifest.Load();
        materials.TerrainTags["c01.outside"] = [];
        screen.ConfigureGround(TerrainView.Factory(materials));
        GuiButton(MouseButton.Middle, true, new Vector2(100, 100));
        CapturedMove(new Vector2(10000, 10000));
        CapturedButton(MouseButton.Middle, false, new Vector2(10000, 10000));
        screen.SelectHit(TacticalHit.Unit(new BoardCell(10, 15), 2));
        GuiButton(MouseButton.Right, true, Field(new Vector2(16, 16)));
        Require(screen.SelectedUnitId == 2, "Canonical outside terrain excludes holes even when material tags say playable");
        GuiButton(MouseButton.Left, true, Field(new Vector2(16, 16)));
        CapturedButton(MouseButton.Left, false, Field(new Vector2(16, 16)));
        Require(screen.SelectedUnitId == 2, "Outside-ground cells cannot receive primary tactical selection");
        var previous = world.Position;
        GuiButton(MouseButton.Middle, true, Field(new Vector2(16, 16)));
        CapturedMove(Field(new Vector2(16, 16)) + new Vector2(-20, -20));
        CapturedButton(MouseButton.Middle, false, Field(new Vector2(16, 16)));
        Require(world.Position != previous, "Irregular holes remain valid camera drag surfaces");
        Require(session.GetSnapshot().State.GetRawText() == snapshot.State.GetRawText(), "Detached fixture setup never mutates the original session");
        Bind(session);
        materials = WorldMaterialsManifest.Load();
        var actorCell = session.GetTacticalQueries(0).Unit(2)!.At;
        var mapState = state["map"]!;
        var actorTerrain = mapState["tiles"]![actorCell.Y * mapState["width"]!.GetValue<int>() + actorCell.X]!.GetValue<string>();
        materials.TerrainTags[actorTerrain] = ["outside"];
        screen.ConfigureGround(TerrainView.Factory(materials));
        var actor = BoardField(ActorPoint());
        GuiButton(MouseButton.Left, true, actor);
        CapturedButton(MouseButton.Left, false, actor);
        Require(screen.SelectedUnitId == 2, "Material outside tags cannot block primary input on canonical playable terrain");
        GuiButton(MouseButton.Right, true, actor);
        Require(screen.SelectedUnitId is null, "Material outside tags cannot block right-click cancellation on canonical playable terrain");
        Require(session.GetSnapshot().State.GetRawText() == snapshot.State.GetRawText(), "Disagreeing material metadata cannot advance the session");
    }

    private async Task CheckFollowAndBusyActions()
    {
        foreach (var (computer, hidden, far) in new[] { (false, false, false), (false, false, true), (true, false, true), (true, true, true) })
        {
            var session = new GrayFlagSession(new(engine, presentation, new JsonArray()), level);
            var projected = new ProjectedSession(session, computer, hidden);
            Bind(projected);
            // Cover both visible hover and offscreen human no-follow; AI cases prove follow/concealment.
            var panTo = far ? new Vector2(-10000, -10000) : new Vector2(80, 80);
            GuiButton(MouseButton.Middle, true, new Vector2(100, 100));
            CapturedMove(panTo);
            CapturedButton(MouseButton.Middle, false, panTo);
            var previous = world.Position;
            var exits = 0;
            var saves = 0;
            var restarts = 0;
            screen.BindApplicationActions(() => saves++, null, () => restarts++, () => exits++);
            var exit = Buttons(screen).Single(button => button.Text == "战役营地");
            var save = Buttons(screen).Single(button => button.Text == "保存");
            var restart = Buttons(screen).Single(button => button.Text == "重新开始");
            GuiButton(MouseButton.Left, true, new Vector2(150, 150));
            var destination = TacticalSceneInputChecks.Move(screen, projected);
            var during = world.Position;
            if (computer && !hidden)
            {
                var expected = new BattlefieldCamera(new(screen.Board.FieldSize.X, screen.Board.FieldSize.Y),
                    new(74, 62, 74, 74), new(0, 0));
                expected.Resize(new(map.Size.X, map.Size.Y), new(16, 110, 16, 134));
                var projectedDestination = screen.Board.Projection.CellCenter(new(destination.X, destination.Y));
                expected.CenterOn(new(projectedDestination.X, projectedDestination.Y));
                Near(during, new((float)expected.FieldOrigin.X, (float)expected.FieldOrigin.Y), "Visible AI command follows the canonical final path point");
            }
            else
                Near(during, previous, hidden ? "Hidden AI command cannot reveal its camera location" : "Human movement does not auto-follow");
            if (!hidden)
                Require(screen.IsPresenting, "Visible moves must start the timeline exercised by the busy-state assertions.");
            if (screen.IsPresenting)
            {
                var revision = session.GetSnapshot().Revision;
                exit.EmitSignal(Button.SignalName.Pressed);
                restart.EmitSignal(Button.SignalName.Pressed);
                save.EmitSignal(Button.SignalName.Pressed);
                Require(saves == 0, "Application callbacks must wait until native popup dispatch completes.");
                await Layout();
                Require(exits == 0 && restarts == 0 && saves == 0 && save.Disabled, "Busy system actions reflect the application save/load idle contract without dispatching callbacks");
                Wheel(MouseButton.WheelUp, ctrl: true);
                screen._Process(0);
                GuiButton(MouseButton.Left, false, new Vector2(150, 150));
                Near(world.Position, during, "Busy map input cannot move the camera");
                Require(session.GetSnapshot().Revision == revision && screen.SelectedUnitId is null, "Busy gestures cannot dispatch or select");
                if (!computer && far)
                {
                    var at = Field(new Vector2(destination.X + .5f, destination.Y + .5f) * 32);
                    Require(!new Rect2(Vector2.Zero, map.Size).HasPoint(at), "Far-panned human fixture must exercise an offscreen target.");
                    map.EmitSignal(Control.SignalName.GuiInput, new InputEventMouseMotion { Position = at });
                    var hud = (TacticalHud)screen.FindChild("TacticalHud", true, false);
                    Require(!hud.Projection!.Sections.Any(section => section.Key == "tile")
                        && session.GetSnapshot().Revision == revision && screen.SelectedUnitId is null,
                        "Off-viewport busy motion must not expose terrain or change tactical state.");
                }
                if (!computer && !far)
                {
                    // Inspect an actually stationary actor. The moving sprite still covers its old cell,
                    // while its canonical occupant has already moved to the committed destination.
                    var target = session.GetTacticalQueries(0).Unit(5)!.At;
                    var at = BoardField(ActorPoint(5, target));
                    Require(new Rect2(Vector2.Zero, map.Size).HasPoint(at), "Busy hover fixture must lie inside the actual map viewport.");
                    map.EmitSignal(Control.SignalName.GuiInput, new InputEventMouseMotion { Position = at });
                    var hud = (TacticalHud)screen.FindChild("TacticalHud", true, false);
                    Require(hud.Projection!.Sections.Any(section => section.Key == "tile") && hud.Projection.Portrait?.ActorKey == "roderick-reserve",
                        $"Busy pointer motion projects hovered terrain and visible inspection without tactical selection: target {target}, picked {screen.Board.Pick((at - world.Position) / world.Scale)}, portrait {hud.Projection.Portrait?.ActorKey}, sections {string.Join(',', hud.Projection.Sections.Select(section => section.Key))}.");
                    var portrait = hud.Projection.Portrait;
                    map.EmitSignal(Control.SignalName.MouseExited);
                    await Layout();
                    Require(!hud.Projection!.Sections.Any(section => section.Key == "tile") && hud.Projection.Portrait == portrait,
                        "Busy mouse leave clears cursor terrain but preserves source inspection.");
                    Require(session.GetSnapshot().Revision == revision && screen.SelectedUnitId is null, "Busy hover and leave never commit or arm a unit.");
                }

            }
            Settle();
            GuiButton(MouseButton.Left, false, new Vector2(150, 150));
            Require(screen.SelectedUnitId is null, "Presentation start canceled the pre-existing pointer gesture");
            exit.EmitSignal(Button.SignalName.Pressed);
            await Layout();
            var campPrompt = (ConfirmationDialog)screen.FindChild("CampConfirmation", true, false);
            Require(exits == 0 && campPrompt.Visible, "Settled camp exit requests confirmation before invoking navigation.");
            campPrompt.EmitSignal(ConfirmationDialog.SignalName.Confirmed);
            await Layout();
            Require(exits == 1, "Confirmed camp exit invokes once through the current mounted binding");
            Bind(new GrayFlagSession(new(engine, presentation, new JsonArray()), level));
            exit.EmitSignal(Button.SignalName.Pressed);
            await Layout();
            Require(exits == 1, "An old-binding camp button cannot invoke after a rebind");
        }
    }

    private async Task CheckTransientFeedback()
    {
        // Drive only presentation time explicitly, without wall-clock waits or timer races.
        screen.SetProcess(false);
        try
        {
            var session = new GrayFlagSession(new(engine, presentation, new JsonArray()), level);
            Bind(session);
            await Layout();
            var feedback = (Label)screen.FindChild("BattleFeedback", true, false);
            var panel = (Control)screen.FindChild("FeedbackPanel", true, false);
            TacticalSceneInputChecks.Move(screen, session);
            Require(session.Revision == 1 && screen.IsPresenting && !panel.IsVisibleInTree(),
                "A real accepted movement retains command feedback offscreen during presentation.");
            var message = feedback.Text;
            screen._Process(10);
            Require(feedback.Text == message && !panel.Visible, "Playback neither displays nor consumes command feedback reading time.");
            Settle();
            var committed = session.GetSnapshot().State.GetRawText();
            screen._Process(.5);
            screen.SetApplicationBusy(true);
            screen._Process(10);
            screen.SetApplicationBusy(false);
            Require(feedback.Text == message && panel.Visible, "Application work pauses transient feedback expiry.");
            ((Button)screen.FindChild("SystemMenuButton", true, false)).EmitSignal(Button.SignalName.Pressed);
            await Layout();
            var menu = (PopupPanel)screen.FindChild("SystemMenu", true, false);
            Require(menu.Visible && !panel.Visible, "The actual system popup suppresses competing command feedback.");
            screen._Process(10);
            menu.Hide();
            await Layout();
            screen._Process(2);
            Require(feedback.Text == message && panel.Visible, "Closing a modal preserves the unspent feedback reading time.");
            screen._Process(.6);
            Require(feedback.Text.Length == 0 && !feedback.Visible && !panel.Visible && feedback.TooltipText.Length == 0,
                "Three visible idle seconds clear successful command text, tooltip and obstructing panel.");
            Require(session.GetSnapshot().State.GetRawText() == committed && session.Revision == 1,
                "Feedback expiry cannot dispatch commands or change canonical state.");

            screen.ShowFeedback("第一条成功提示", transient: true);
            screen._Process(2);
            screen.ShowFeedback("最新成功提示", transient: true);
            screen._Process(2);
            Require(feedback.Text == "最新成功提示" && panel.Visible,
                "A newer transient message receives a fresh full reading interval.");
            screen._Process(1.1);
            Require(feedback.Text.Length == 0 && !panel.Visible,
                "The replacement transient message expires on its own deadline.");

            screen.ShowFeedback("旧成功提示", transient: true);
            screen._Process(2);
            screen.ShowFeedback("持久拒绝原因");
            screen._Process(10);
            Require(feedback.Text == "持久拒绝原因" && panel.Visible,
                "A newer persistent reason is not cleared by an older transient deadline.");
            screen.ShowFeedback("重新绑定前的成功提示", transient: true);
            Bind(new GrayFlagSession(new(engine, presentation, new JsonArray()), level));
            Require(feedback.Text.Length == 0 && !panel.Visible, "Rebinding immediately clears old feedback.");
            screen.ShowFeedback("新会话持久提示");
            screen._Process(10);
            Require(feedback.Text == "新会话持久提示" && panel.Visible,
                "An old binding cannot expire feedback owned by the new session.");
        }
        finally
        {
            screen.SetProcess(true);
        }
    }

    private async Task CheckUnmountAndRebind()
    {
        Bind(new GrayFlagSession(new(engine, presentation, new JsonArray()), level));
        var exits = 0;
        var restarts = 0;
        screen.BindApplicationActions(onRestart: () => restarts++, onExit: () => exits++);
        var exit = Buttons(screen).Single(button => button.Text == "战役营地");
        var restart = Buttons(screen).Single(button => button.Text == "重新开始");
        restart.EmitSignal(Button.SignalName.Pressed);
        await Layout();
        var confirmation = screen.GetChildren().OfType<ConfirmationDialog>().Single();
        Bind(new GrayFlagSession(new(engine, presentation, new JsonArray()), level));
        screen.BindApplicationActions(onRestart: () => restarts += 100, onExit: () => exits += 100);
        confirmation.EmitSignal(ConfirmationDialog.SignalName.Confirmed);
        Require(restarts == 0, "A superseded restart dialog cannot invoke the newer binding's callback");
        GuiButton(MouseButton.Left, true, BoardField(ActorPoint()));
        RemoveChild(screen);
        exit.EmitSignal(Button.SignalName.Pressed);
        screen._Input(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false });
        Require(exits == 0, "Unmounted application callback cannot exit camp");
        AddChild(screen);
        Bind(new GrayFlagSession(new(engine, presentation, new JsonArray()), level));
        GuiButton(MouseButton.Left, false, BoardField(ActorPoint()));
        Require(screen.SelectedUnitId is null, "Reattached screen cannot replay an old held gesture");
        Near(world.Scale, Vector2.One * 1.25f, "Explicit rebind after reattach restores a usable camera");
        screen.QueueFree();
    }

    private void Settle()
    {
        for (var i = 0; i < 100 && screen.IsPresenting; i++)
            screen.Board.AdvancePresentation(.1);
        Require(!screen.IsPresenting, "Presentation settles before the next order");
    }
    private Vector2 BoardField(Vector2 point) => world.Position + point * world.Scale;
    private Vector2 Field(Vector2 point) => world.Position + screen.Board.Projection.Project(point) * world.Scale;
    private Vector2 Global(Vector2 point) => map.GetGlobalTransformWithCanvas() * point;
    private void GuiButton(MouseButton button, bool pressed, Vector2 point) => map.EmitSignal(Control.SignalName.GuiInput,
        new InputEventMouseButton { ButtonIndex = button, Pressed = pressed, Position = point });
    private void CapturedButton(MouseButton button, bool pressed, Vector2 point) => screen._Input(
        new InputEventMouseButton { ButtonIndex = button, Pressed = pressed, Position = Global(point) });
    private void CapturedMove(Vector2 point) => screen._Input(new InputEventMouseMotion { Position = Global(point) });
    private void Wheel(MouseButton button, bool ctrl = false, bool meta = false, float factor = 1) =>
        map.EmitSignal(Control.SignalName.GuiInput, new InputEventMouseButton
        {
            ButtonIndex = button,
            Pressed = true,
            Position = new Vector2(13, 17),
            CtrlPressed = ctrl,
            MetaPressed = meta,
            Factor = factor
        });
    private static IEnumerable<Button> Buttons(Node node)
    {
        foreach (var child in node.GetChildren())
        {
            if (child is Button button)
                yield return button;
            foreach (var descendant in Buttons(child))
                yield return descendant;
        }
    }
    private void Near(Vector2 actual, Vector2 expected, string message) => Require(actual.DistanceTo(expected) < .002f,
        $"{message}: expected {expected}, actual {actual}");
    private void Require(bool condition, string message)
    {
        assertions++;
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private sealed class ProjectedSession(GrayFlagSession inner, bool computer, bool hidden) : ITacticalBattleSession
    {
        public long Revision => inner.Revision;
        public int SnapshotReads
        {
            get; private set;
        }
        public BattleSnapshot GetSnapshot()
        {
            SnapshotReads++;
            var snapshot = inner.GetSnapshot();
            if (snapshot.Transition is not { } original)
                return snapshot;
            var transition = new BattlePresentationTransition(original.Revision, original.Before, original.Action,
                original.Events, original.After, computer, hidden ? new HashSet<int>() : original.BeforeVisibleUnitIds,
                original.EventDescriptions);
            return snapshot with
            {
                Transition = transition
            };
        }
        public ITacticalSelectionQueries GetTacticalQueries(long binding) => inner.GetTacticalQueries(binding);
        public TacticalHudProjection ProjectHud(TacticalStamp stamp, TacticalSelection selection, TacticalHit? cursor, int? inspectId, bool busy,
            TacticalMoveReadout? move = null, bool routeCaption = false) => inner.ProjectHud(stamp, selection, cursor, inspectId, busy, move, routeCaption);
        public BattleDispatchResult Undo(long expectedRevision) => inner.Undo(expectedRevision);
        public BattleDispatchResult Dispatch(JsonElement action, long expectedRevision) => inner.Dispatch(action, expectedRevision);
    }
}
