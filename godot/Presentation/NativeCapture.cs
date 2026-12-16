#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Godot;
using Empire.Application;
using Empire.Core.Engine;
using Empire.Localization;
using Empire.Presentation.Tactical;

namespace Empire.Presentation;

/// <summary>
/// Opt-in verification harness around the real application scene. F12 saves the
/// actual native viewport, without MovieWriter changing its target aspect ratio.
/// </summary>
public partial class NativeCapture : Node
{
    private string _directory = "";
    private int _journalFixtureReceipts;
    private int _sequence;
    private bool _capturing;
    private bool _motionArmed;
    private bool _motionCapturing;
    private int _motionSequence;
    private Vector2I _openingSize = new(1920, 1080);
    private int? _idleCaptureFrames;
    private int _idleCaptureStride = 1;
    private MiniatureRenderPreset? _miniaturePreset;
    private MiniatureBoardView? _presetBoard;
    private bool _samplingFrames;
    private int _frameSampleSequence;

    public override async void _Ready()
    {
        try
        {
            var argument = OS.GetCmdlineUserArgs().SingleOrDefault(value => value.StartsWith("--capture-dir=", StringComparison.Ordinal));
            var contactCheck = OS.GetCmdlineUserArgs().Contains("--check-c01-contact");
            if (argument is null || DisplayServer.GetName() == "headless" && !contactCheck)
                throw new InvalidOperationException("NativeCapture requires a real display and explicit --capture-dir=<absolute path>.");
            _directory = argument["--capture-dir=".Length..];
            if (!Path.IsPathFullyQualified(_directory))
                throw new InvalidOperationException("Capture directory must be absolute.");
            _idleCaptureFrames = PositiveCaptureArgument("--capture-idle-frames");
            var idleStride = PositiveCaptureArgument("--capture-idle-stride");
            if (idleStride is not null && _idleCaptureFrames is null)
                throw new InvalidOperationException("--capture-idle-stride requires --capture-idle-frames.");
            _idleCaptureStride = idleStride ?? 1;
            var preset = OS.GetCmdlineUserArgs().SingleOrDefault(value => value.StartsWith("--miniature-perf=", StringComparison.Ordinal));
            if (preset is not null)
                _miniaturePreset = preset["--miniature-perf=".Length..] switch
                {
                    "reference" => MiniatureRenderPreset.Reference,
                    "no-msaa" => MiniatureRenderPreset.NoMsaa,
                    "no-shadows" => MiniatureRenderPreset.NoShadowsDiagnostic,
                    _ => throw new InvalidOperationException("Expected --miniature-perf=reference, no-msaa or no-shadows.")
                };
            Directory.CreateDirectory(_directory);
            var sceneArgument = OS.GetCmdlineUserArgs().SingleOrDefault(value => value.StartsWith("--capture-scene=", StringComparison.Ordinal));
            var review = OS.GetCmdlineUserArgs().Contains("--capture-c01-review");
            var epilogue = OS.GetCmdlineUserArgs().Contains("--capture-c01-epilogue");
            BattleResultScreen? resultEvidence = null;
            var opening = epilogue || review || OS.GetCmdlineUserArgs().Contains("--capture-c01-opening");
            var scenePath = sceneArgument is null ? "res://Scenes/GrayFlagGame.tscn" : sceneArgument["--capture-scene=".Length..];
            if (opening)
            {
                if (sceneArgument is not null || OS.GetCmdlineUserArgs().Contains("--level-entry-fixture"))
                    throw new InvalidOperationException("C01 opening capture requires the normal game entry and no entry fixture.");
                PackageChecks.RequireFreshTemporaryData(allowShaderCache: true);
                if (epilogue)
                {
                    var engine = new BattleEngine(PresentationJson.Load<System.Text.Json.Nodes.JsonArray>("res://data/content-packs.json"));
                    C01MissionChecks.CheckCampaignRoutes(engine, (definition, settlement) =>
                        CampaignSlotStorage.Save(definition, settlement, ProjectSettings.GlobalizePath(GrayFlagGame.CampaignSavePath)),
                        litWitness: !OS.GetCmdlineUserArgs().Contains("--unlit-landing"),
                        resultWitness: !OS.GetCmdlineUserArgs().Contains("--capture-c01-settlement") ? null :
                            (summary, shell, roster) =>
                            {
                                resultEvidence = new BattleResultScreen();
                                AddChild(resultEvidence);
                                resultEvidence.ShowResult("victory", summary, () => { }, shell, () => { }, roster, field: true);
                            });
                }
            }
            if (!scenePath.StartsWith("res://Scenes/", StringComparison.Ordinal) || !scenePath.EndsWith(".tscn", StringComparison.Ordinal))
                throw new InvalidOperationException("Capture target must be an explicit project scene.");
            var scene = ResourceLoader.Load<PackedScene>(scenePath).Instantiate();
            AddChild(scene);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            var sizeArgument = OS.GetCmdlineUserArgs().SingleOrDefault(value => value.StartsWith("--capture-size=", StringComparison.Ordinal));
            if (sizeArgument is not null)
            {
                var dimensions = sizeArgument["--capture-size=".Length..].Split('x');
                if (dimensions.Length != 2 || !int.TryParse(dimensions[0], out var width) || !int.TryParse(dimensions[1], out var height)
                    || width < 640 || height < 480)
                    throw new InvalidOperationException("Capture size must be WIDTHxHEIGHT, at least 640x480.");
                if (opening && (width < 960 || height < 640))
                    throw new InvalidOperationException("C01 capture requires at least the supported 960×640 battle viewport.");
                _openingSize = new Vector2I(width, height);
                GetWindow().Size = _openingSize;
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            }
            if (OS.GetCmdlineUserArgs().Contains("--level-entry-fixture"))
            {
                var marker = new Label { Text = "关卡入场夹具 · 非连续通关", Position = new Vector2(340, 64), ZIndex = 4096 };
                marker.AddThemeFontSizeOverride("font_size", 14);
                marker.AddThemeColorOverride("font_color", Colors.White);
                marker.AddThemeColorOverride("font_shadow_color", Colors.Black);
                marker.AddThemeConstantOverride("shadow_outline_size", 4);
                AddChild(marker);
                GetWindow().Title = "Empire LEVEL ENTRY FIXTURE — canonical battle, controlled prior outcome";
            }
            if (opening)
            {
                if (scene is not GrayFlagGame game)
                    throw new InvalidOperationException("Expected the formal game scene.");
                if (epilogue)
                {
                    if (resultEvidence is { } view)
                    {
                        MoveChild(view, GetChildCount() - 1);
                        await CapturePlate("settlement-replay");
                        RemoveChild(view);
                        view.QueueFree();
                    }
                    await CaptureEpilogue(game);
                    GetTree().Quit(0);
                    return;
                }
                if (OS.GetCmdlineUserArgs().Contains("--capture-c01-menu"))
                    await CapturePlate("campaign-menu");
                await EnterC01Opening(game);
                if (review)
                {
                    if (OS.GetCmdlineUserArgs().Contains("--capture-c01-live-victory"))
                        await CaptureLiveC01Victory(game);
                    else if (contactCheck || OS.GetCmdlineUserArgs().Contains("--capture-c01-contact"))
                        await CaptureC01Contact(game, !contactCheck);
                    else if (OS.GetCmdlineUserArgs().Contains("--capture-c01-stair"))
                        await CaptureC01Stair(game);
                    else if (OS.GetCmdlineUserArgs().Contains("--capture-ferry"))
                        await CaptureFerry(game);
                    else
                        await CaptureC01Review(game);
                    GetTree().Quit(0);
                }
                else
                    Capture(quitAfter: true);
            }
            else
                Capture();
        }
        catch (Exception error)
        {
            GD.PushError(error.ToString());
            GetTree().Quit(1);
        }
    }

    private async Task CapturePlate(string name)
    {
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        SaveViewportPng(Path.Combine(_directory, $"native-{++_sequence:000}-{name}.png"), checkOpeningSize: true);
    }

    private async Task EnterC01Opening(GrayFlagGame game)
    {
        var storyReview = OS.GetCmdlineUserArgs().Contains("--capture-ferry-story");
        await PressOpeningButton(game, "NewCampaign");
        for (var beat = 0; game.FindChild("Choice_steady-advance", true, false) is not Button; beat++)
        {
            if (beat == 40)
                throw new InvalidOperationException("The opening did not reach its authored choice.");
            if (storyReview)
            {
                var screen = game.GetChildren().OfType<StoryScreen>().Single();
                if (screen is { PresentedId: "c01/prologue", BeatIndex: 1 }) await CapturePlate("prologue");
                if (screen is { PresentedId: "c01/brief-01", BeatIndex: 1 })
                {
                    await CapturePlate("briefing");
                    await PressOpeningButton(game, "MissionDisclosure");
                    if (screen.BeatIndex != 1 || screen.FindChild("MissionBrief", true, false) is not Control { Visible: true })
                        throw new InvalidOperationException("Reading the dispatch must not consume a dialogue beat.");
                    await PressOpeningButton(game, "MissionDisclosure");
                }
                if (screen is { PresentedId: "c01/brief-01", BeatIndex: 2 })
                {
                    if (screen.FindChild("MissionBrief", true, false) is not Control { Visible: true })
                        throw new InvalidOperationException("The last beat must open the mission orders.");
                    if (OS.GetCmdlineUserArgs().Contains("--check-c01-crossing-brief"))
                    {
                        CheckCrossingDialogueChrome(screen);
                        if (screen.PresentedStory?.Mission is not { } terms
                            || !terms.Objective.Contains("击退三名前锋", StringComparison.Ordinal)
                            || !terms.Lesson.Contains("选「停步点灯」", StringComparison.Ordinal)
                            || !terms.Lesson.Contains("仍在场才会回应", StringComparison.Ordinal))
                            throw new InvalidOperationException("The orders must distinguish the actual victory conditions from the optional named move.");
                        GD.Print("C01_CROSSING_BRIEF_MATCHES_BOARD_OK");
                    }
                    await CapturePlate("orders");
                }
            }
            await PressOpeningButton(game, "StoryPrimary");
        }
        if (storyReview) await CapturePlate("command");
        var rushed = OS.GetCmdlineUserArgs().Contains("--c01-rush-deployment");
        var checkFormation = OS.GetCmdlineUserArgs().Contains("--check-c01-opening-formation");
        await PressOpeningButton(game, rushed ? "Choice_rush-north-hill" : "Choice_steady-advance");
        var staging = game.GetChildren().OfType<CampaignStagingScreen>().SingleOrDefault();
        if (staging?.Presented?.LevelId != "c01-01")
            throw new InvalidOperationException("Expected the actual C01 first-level staging screen.");
        if (checkFormation)
        {
            var view = staging.Presented;
            var status = view.Roster.Single(unit => unit.Id == "torren").Status;
            if (!status.Contains(rushed ? "生命 73%" : "生命 100%", StringComparison.Ordinal)
                || view.ActionNote.Contains("960", StringComparison.Ordinal)
                || staging.FindChild("Roster_torren", true, false)?.FindChild("OpeningStatus", true, false)
                    is not Label liveStatus || liveStatus.GetLineCount() != 1
                || liveStatus.GetThemeColor("font_color") != new Color(rushed ? "#ffd0a7" : "#c6d0c9")
                || staging.FindChild("StartBattle", true, false) is not Button { Disabled: false } start
                || start.GetThemeStylebox("focus") is not StyleBoxFlat { BorderWidthBottom: 2 }
                || staging.FindChild("StagingCard", true, false) is not PanelContainer frame
                || frame.GetThemeStylebox("panel") is not StyleBoxFlat { BgColor.A: > .60f and < .82f, BorderWidthTop: 0 })
                throw new InvalidOperationException($"The real C01 deployment order must show its actual opening health on a legible surface: {status}.");
        }
        if (storyReview) await CapturePlate("staging");
        await PressOpeningButton(game, "StartBattle");
        for (var frame = 0; frame < 120; frame++)
        {
            if (FindBattleScreen(game) is { DisplayedRevision: 0 } battle
                && battle.Board is { ProjectionUnitCount: > 0, IsPresenting: false } board && board.IsVisibleInTree())
            {
                if (DisplayServer.GetName() != "headless")
                {
                    await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                    await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                }
                if (checkFormation)
                {
                    var torren = board.FindChild("Unit_2", true, false)
                        ?? throw new InvalidOperationException("The selected deployment must stage Torren on the board.");
                    var actual = board.Projection.LogicalCellContact(rushed
                        ? new Empire.Core.Geometry.Coord(8, 9) : new Empire.Core.Geometry.Coord(7, 13));
                    if (torren.GetMeta("hp").AsDouble() != (rushed ? 72 : 98)
                        || torren.GetMeta("logical_contact").AsVector2() != actual)
                        throw new InvalidOperationException("The UI decision must affect the same registered actor foot and health when combat opens.");
                    GD.Print($"C01_OPENING_FORMATION_READOUT_OK rushed={rushed} hp={torren.GetMeta("hp")} contact={actual}");
                }
                GD.Print($"C01_OPENING_READY renderedUnits={board.RenderedUnitCount} projectedUnits={board.ProjectionUnitCount}");
                return;
            }
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        }
        throw new InvalidOperationException("The genuine C01 battle never became ready for capture.");
    }

    private static void CheckCrossingDialogueChrome(StoryScreen screen)
    {
        if (screen.FindChild("NarrativeCard", true, false) is not PanelContainer panel
            || panel.GetThemeStylebox("panel") is not StyleBoxFlat { BgColor.A: > .60f and < .82f, BorderWidthTop: 0, BorderWidthBottom: 0 }
            || screen.FindChild("StoryPrimary", true, false) is not Button primary
            || primary.GetThemeStylebox("focus") is not StyleBoxFlat { BorderWidthBottom: 2 })
            throw new InvalidOperationException("Crossing narrative chrome must reveal the illustration while retaining native keyboard focus.");
    }

    private async Task CaptureC01Review(GrayFlagGame game)
    {
        var battle = FindBattleScreen(game) ?? throw new InvalidOperationException("The C01 battle screen is not mounted.");
        await Record("opening", 0, TacticalSelectionKind.Idle);
        if (OS.GetCmdlineUserArgs().Contains("--c01-rush-deployment"))
            return;
        if (OS.GetCmdlineUserArgs().Contains("--check-c01-underbridge-flow"))
            await CheckC01UnderbridgeFlow(battle);
        if (OS.GetCmdlineUserArgs().Contains("--check-c01-cascade-flow"))
            await CheckC01CascadeFlow(battle);
        await PressOpeningButton(game, "PartyUnit_2");
        if (battle.SelectedUnitId != 2)
            throw new InvalidOperationException("The real party card did not select Torren.");
        await Record("unit-selected", 0, TacticalSelectionKind.Unit);
        GetViewport().GuiReleaseFocus();
        var routeReadout = OS.GetCmdlineUserArgs().Contains("--check-c01-route-readout");
        if (routeReadout)
        {
            await ClickFoothold(new(7, 12));
            var flat = ((Label)battle.FindChild("SelectionHint", true, false)).Text;
            if (!flat.Contains("落点同高", StringComparison.Ordinal) || battle.DisplayedRevision != 0
                || battle.Selection?.Destination != new BoardCell(7, 12))
                throw new InvalidOperationException($"Native flat route should not promise a climb or dispatch: {flat}.");
            GD.Print($"C01_ROUTE_READOUT_FLAT {flat}");
            await Record("flat-route", 0, TacticalSelectionKind.Destination);
            await PressReviewKey(Key.Escape);
            if (battle.DisplayedRevision != 0 || battle.Selection?.Kind != TacticalSelectionKind.Unit)
                throw new InvalidOperationException("Leaving route planning must return to the unit without committing.");
        }
        if (routeReadout || OS.GetCmdlineUserArgs().Contains("--c01-pointer"))
            await ClickFoothold(new(7, 11));
        else
        {
            await PressReviewKey(Key.W);
            await PressReviewKey(Key.W);
            await PressReviewKey(Key.Enter);
        }
        if (battle.Selection?.Destination != new BoardCell(7, 11)
            || battle.Selection.Path.Count < 3
            || battle.FindChild("TerrainContext", true, false) is not Control { Visible: true })
            throw new InvalidOperationException("Expected Torren's real highland movement preview and visible terrain context.");
        if (routeReadout)
        {
            var caption = (Label)battle.FindChild("SelectionHint", true, false);
            if (!caption.Text.Contains("落点高 1 层", StringComparison.Ordinal)
                || !caption.Text.Contains("移动消耗 ", StringComparison.Ordinal)
                || caption.GetLineCount() != 1 || battle.DisplayedRevision != 0)
                throw new InvalidOperationException($"Native uphill preview should show one readable grounded route receipt: {caption.Text}.");
            GD.Print($"C01_ROUTE_READOUT_UPHILL {caption.Text}");
        }
        if (OS.GetCmdlineUserArgs().Contains("--check-c01-portrait-stage"))
        {
            var hud = battle.GetNode<Empire.Presentation.Tactical.TacticalHud>("TacticalHud");
            var portrait = hud.GetNode<Control>("PortraitMedallion");
            var unit = hud.GetNode<Control>("unit");
            var roster = hud.GetNode<Control>("PartyStrip");
            if (portrait.GetGlobalRect().Intersects(unit.GetGlobalRect()) || portrait.Size.X < 190
                || roster.GetGlobalRect().Position.Y < 960 || portrait.MouseFilter != Control.MouseFilterEnum.Stop
                || unit.FindChild("VitalCaption", true, false) is not Label { } caption || caption.GetLineCount() != 1
                || unit.FindChild("VitalValue", true, false) is not Label { } hp || hp.GetLineCount() != 1)
                throw new InvalidOperationException("Hero face, vitals and bottom team rail must read separately without clicking through.");
            var viewport = GetViewport();
            var p = portrait.GetGlobalRect().GetCenter();
            using (var hover = new InputEventMouseMotion { Position = p, GlobalPosition = p })
                viewport.PushInput(hover, true);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            if (viewport.GuiGetHoveredControl() != portrait)
                throw new InvalidOperationException("The enlarged portrait must retain the visible pointer hit.");
            foreach (var pressed in new[] { true, false })
            {
                using var click = new InputEventMouseButton { ButtonIndex = MouseButton.Left, Position = p,
                    GlobalPosition = p, Pressed = pressed };
                viewport.PushInput(click, true);
            }
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            if (battle.DisplayedRevision != 0 || battle.Selection?.Destination != new BoardCell(7,11))
                throw new InvalidOperationException("Clicking the portrait must not issue a command or deselect the landing.");
            GD.Print("C01_PORTRAIT_STAGE_ANCHORS_AND_PICKING_OK");
            var ground = battle.Board.Projection.CellContact(new Empire.Core.Geometry.Coord(7, 11));
            var back = battle.Board.GetGlobalTransformWithCanvas() * ground;
            using var returnHover = new InputEventMouseMotion { Position = back, GlobalPosition = back };
            viewport.PushInput(returnHover, true);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        }
        if (OS.GetCmdlineUserArgs().Contains("--check-c01-move-footprint"))
        {
            var overlay = (BoardOverlay)battle.FindChild("LegalTargets", true, false);
            if (overlay.OutlinedMoveStop != battle.Selection?.Destination || overlay.OutlinedMoveStop != new BoardCell(7, 11))
                throw new InvalidOperationException("The active field outline must be the exact reachable landing being previewed.");
            GD.Print("C01_PROJECTED_MOVE_FOOTPRINT_OK");
        }
        await Record("move-preview", 0, TacticalSelectionKind.Destination);
        if (OS.GetCmdlineUserArgs().Contains("--check-c01-terrain-focus"))
        {
            var other = new BoardCell(7, 12);
            var marker = CampaignNavigationPointer.Find(battle, TacticalHit.Ground(other))
                ?? throw new InvalidOperationException("The neighborhood must have a genuinely hoverable separate step.");
            using (var motion = new InputEventMouseMotion { Position = marker, GlobalPosition = marker })
                GetViewport().PushInput(motion, true);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            var fieldHud = battle.GetNode<TacticalHud>("TacticalHud");
            AssertTerrain("7, 11", "海拔 2", true);
            if (battle.Selection?.Destination != new BoardCell(7, 11) || battle.DisplayedRevision != 0)
                throw new InvalidOperationException("Hover must not change the planned landing or issue an order.");
            await Record("hover-other-cell", 0, TacticalSelectionKind.Destination);
            await PressReviewKey(Key.Escape);
            AssertTerrain("7, 12", "海拔 1", false);
            await Record("terrain-released", 0, TacticalSelectionKind.Unit);
            await ClickFoothold(new(7, 11));
            GD.Print("C01_TERRAIN_FOCUS_AND_RELEASE_OK landing=7,11 height=2 hovered=7,12 height=1");

            void AssertTerrain(string coordinate, string elevation, bool landing)
            {
                var terrain = fieldHud.GetNode<Control>("TerrainContext");
                var heading = terrain.GetNode<Label>("Content/Heading/TerrainName").Text;
                if (terrain.GetNode<Label>("Content/Heading/Coordinate").Text != coordinate
                    || !terrain.GetNode<Label>("Content/Facts").Text.Contains(elevation, StringComparison.Ordinal)
                    || heading.StartsWith("落点 · ", StringComparison.Ordinal) != landing)
                    throw new InvalidOperationException($"The native terrain card must match {coordinate} at {elevation}, landing={landing}; was {heading}.");
            }
        }
        if (OS.GetCmdlineUserArgs().Contains("--check-c01-translucent-hud"))
        {
            var tray = (Panel)battle.FindChild("OrderTray", true, false);
            var terrain = (Control)battle.FindChild("TerrainContext", true, false);
            var hint = (Label)battle.FindChild("SelectionHint", true, false);
            if (tray.GetThemeStylebox("panel") is not StyleBoxFlat plate || plate.BgColor.A is < .5f or > .75f
                || tray.Modulate.A != 1 || tray.MouseFilter != Control.MouseFilterEnum.Stop
                || terrain.GetGlobalRect().Position.Y < 850 || hint.GetGlobalRect().Position.Y > 125)
                throw new InvalidOperationException("The translucent layer, input ownership and field HUD anchors must be independent.");
            var rect = tray.GetGlobalRect();
            var point = rect.Position + new Vector2(3, 5);
            var viewport = GetViewport();
            using (var hover = new InputEventMouseMotion { Position = point, GlobalPosition = point })
                viewport.PushInput(hover, true);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            if (viewport.GuiGetHoveredControl() != tray)
                throw new InvalidOperationException("A transparent tray still owns its actual pointer region.");
            foreach (var pressed in new[] { true, false })
            {
                using var click = new InputEventMouseButton { ButtonIndex = MouseButton.Left, Position = point,
                    GlobalPosition = point, Pressed = pressed };
                viewport.PushInput(click, true);
            }
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            if (battle.Selection?.Destination != new BoardCell(7, 11) || battle.DisplayedRevision != 0)
                throw new InvalidOperationException("A transparent tray must not send the click through to the board.");
            GD.Print("C01_TRANSPARENT_HUD_PICKING_OK");
        }
        if (OS.GetCmdlineUserArgs().Contains("--check-c01-action-plane"))
        {
            var foot = battle.Board.Projection.CellContact(new Empire.Core.Geometry.Coord(7, 11));
            var view = battle.Board.GetGlobalTransformWithCanvas() * foot;
            var lens = (ColorRect)battle.FindChild("StageLens", true, false);
            var frame = ((ShaderMaterial)lens.Material).GetShaderParameter("action_frame").AsVector4();
            if (!new Vector2(frame.X, frame.Y).IsEqualApprox(view) || frame.Z > -50000f || battle.DisplayedRevision != 0)
                throw new InvalidOperationException("The action lens must follow the actual uncommitted rendered foothold.");
            GD.Print("C01_ACTION_PLANE_TRACKS_REAL_FOOT_WITHOUT_COMMIT_OK");
        }
        await PressReviewKey(Key.W);
        for (var frame = 0; battle.IsPresenting && frame < 600; frame++)
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await Record("move-committed", 1, TacticalSelectionKind.Idle);
        if (OS.GetCmdlineUserArgs().Contains("--c01-edge-motion"))
        {
            var view = GetViewport();
            var board = battle.Board;
            var original = board.GetGlobalTransformWithCanvas();
            var pointer = new Vector2(920, 520);
            using (var down = new InputEventMouseButton { ButtonIndex = MouseButton.Middle,
                Position = pointer, GlobalPosition = pointer, Pressed = true })
                view.PushInput(down, true);
            foreach (var offset in new[] { new Vector2(23, -11), new Vector2(63, -31), new Vector2(104, -47) })
            {
                var destination = pointer + offset;
                using var drag = new InputEventMouseMotion { Position = destination, GlobalPosition = destination,
                    ButtonMask = MouseButtonMask.Middle };
                view.PushInput(drag, true);
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                SaveViewportPng(Path.Combine(_directory, $"native-{++_sequence:000}-pan-{offset.X}.png"), checkOpeningSize: true);
            }
            var release = pointer + new Vector2(104, -47);
            using (var up = new InputEventMouseButton { ButtonIndex = MouseButton.Middle,
                Position = release, GlobalPosition = release, Pressed = false })
                view.PushInput(up, true);
            if (board.GetGlobalTransformWithCanvas().IsEqualApprox(original) || battle.DisplayedRevision != 1
                || battle.Selection?.Kind != TacticalSelectionKind.Idle)
                throw new InvalidOperationException("Native panning should move only the camera, not command or selection state.");
            GD.Print("C01_EDGE_MOTION_OK translated real camera, battle revision unchanged");
        }


        async Task ClickFoothold(BoardCell destination)
        {
            var board = battle.Board;
            var point = CampaignNavigationPointer.Find(battle, TacticalHit.Ground(destination))
                ?? throw new InvalidOperationException($"Missing interactive foothold {destination}.");
            using var motion = new InputEventMouseMotion { Position = point, GlobalPosition = point };
            GetViewport().PushInput(motion, true);
            foreach (var pressed in new[] { true, false })
            {
                using var click = new InputEventMouseButton { ButtonIndex = MouseButton.Left, Position = point,
                    GlobalPosition = point, Pressed = pressed };
                GetViewport().PushInput(click, true);
            }
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            GD.Print($"C01_POINTER_ROUTE_OK screen={point} destination={destination}");
        }

        async Task Record(string stage, long revision, TacticalSelectionKind kind)
        {
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            if (FindBattleScreen(game) != battle || battle.DisplayedRevision != revision
                || battle.Selection?.Kind != kind || battle.IsPresenting
                || battle.Board is not { ProjectionUnitCount: 12, RenderedUnitCount: 12, IsPresenting: false })
                throw new InvalidOperationException($"C01 review stage '{stage}' is not the expected real battle state.");
            SaveViewportPng(Path.Combine(_directory, $"native-{++_sequence:000}-{stage}.png"), checkOpeningSize: true);
            GD.Print($"C01_REVIEW_READY stage={stage} revision={revision} selection={kind}");
        }
    }

    private async Task CheckC01CascadeFlow(BattleScreen battle)
    {
        var composition = battle.Board.FindChild("PixelComposition", true, false) as Node2D
            ?? throw new InvalidOperationException("Missing native C01 waterfalls.");
        var waterfalls = composition.GetChildren().OfType<Sprite2D>()
            .Where(item => item.Name.ToString().StartsWith("Waterfall_", StringComparison.Ordinal)).ToArray();
        if (waterfalls.Length != 4
            || waterfalls[0].Material is not ShaderMaterial shader
            || shader.GetShaderParameter("cascade_foam").As<Texture2D>()?.ResourcePath
                != "res://assets/ruins-c01/imagegen/river-foam.png"
            || waterfalls.Any(waterfall => waterfall.Material != shader
                || waterfall.GetInstanceShaderParameter("cascade_length").AsDouble() <= 0
                || waterfall.Texture is not AtlasTexture { Atlas.ResourcePath: "res://assets/ruins-c01/imagegen/scenery-waterfall.png" }))
            throw new InvalidOperationException("Every actual waterfall must carry the shared authored detail without swapping the source silhouette.");
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var initial = GetViewport().GetTexture().GetImage();
        SaveViewportPng(Path.Combine(_directory, $"native-{++_sequence:000}-cascade-a.png"), checkOpeningSize: true);
        var changed = 0;
        for (var pass = 0; pass < 3 && changed < 10; pass++)
        {
            for (var i = 0; i < 6; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            using var later = GetViewport().GetTexture().GetImage();
            changed = waterfalls.Sum(waterfall => ChangedPixels(waterfall, initial, later));
        }
        if (changed < 10 || battle.DisplayedRevision != 0)
            throw new InvalidOperationException($"Expected moving bright details on the real static cascade silhouette: changed={changed}.");
        SaveViewportPng(Path.Combine(_directory, $"native-{++_sequence:000}-cascade-b.png"), checkOpeningSize: true);
        GD.Print($"C01_CASCADES_SOURCE_AND_MOTION_OK falls={waterfalls.Length} changedFoamTexels={changed}");

        static int ChangedPixels(Sprite2D waterfall, Image first, Image second)
        {
            var transform = waterfall.GetGlobalTransformWithCanvas();
            var sprite = waterfall.GetRect();
            var from = transform * sprite.Position;
            var to = transform * sprite.End;
            var inverse = transform.AffineInverse();
            var changes = 0;
            for (var y = Math.Max(0, (int)from.Y); y < Math.Min(first.GetHeight(), (int)to.Y); y++)
            for (var x = Math.Max(0, (int)from.X); x < Math.Min(first.GetWidth(), (int)to.X); x++)
            {
                if (!waterfall.IsPixelOpaque(inverse * new Vector2(x + .5f, y + .5f))) continue;
                var a = first.GetPixel(x, y);
                var b = second.GetPixel(x, y);
                if (a.B > .42f && b.B > .42f && a.B > a.R + .08f && b.B > b.R + .08f
                    && Mathf.Abs(a.B - b.B) > .008f) changes++;
            }
            return changes;
        }
    }

    private async Task CheckC01UnderbridgeFlow(BattleScreen battle)
    {
        var board = battle.Board;
        var composition = board.FindChild("PixelComposition", true, false) as Node2D
            ?? throw new InvalidOperationException("Missing normal C01 pixel composition.");
        var ground = (Node)composition.GetNode("ProjectedGround");
        static System.Collections.Generic.IEnumerable<Node> Descendants(Node node) =>
            node.GetChildren().SelectMany(child => new[] { child }.Concat(Descendants(child)));
        var current = Descendants(ground).OfType<CanvasItem>().Select(item => item.Material).OfType<ShaderMaterial>()
            .First(material => material.GetShaderParameter("has_course").AsBool());
        var route = current.GetShaderParameter("river_course").As<Texture2D>();
        var foam = current.GetShaderParameter("river_foam").As<Texture2D>();
        var water = composition.GetChildren().OfType<Polygon2D>()
            .Where(item => item.Name.ToString().StartsWith("BridgeWater_", StringComparison.Ordinal)).ToArray();
        if (route is null || foam is null || water.Length != 4)
            throw new InvalidOperationException("All four bridge openings must share the active field river and authored foam.");
        var masks = new System.Collections.Generic.List<Vector2[]>();
        foreach (var bridge in water)
        {
            if (bridge.Material is not ShaderMaterial material || !material.GetShaderParameter("under_bridge").AsBool()
                || !material.GetShaderParameter("has_course").AsBool()
                || material.GetShaderParameter("river_course").As<Texture2D>().GetInstanceId() != route.GetInstanceId()
                || material.GetShaderParameter("river_foam").As<Texture2D>().GetInstanceId() != foam.GetInstanceId()
                || material.GetShaderParameter("plane_axis_x").AsVector2() != current.GetShaderParameter("plane_axis_x").AsVector2())
                throw new InvalidOperationException("Bridge and river must sample the identical world phase and source art.");
            var transform = bridge.GetGlobalTransformWithCanvas();
            masks.Add(bridge.Polygon.Select(point => transform * point).ToArray());
        }
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var first = GetViewport().GetTexture().GetImage();
        // A single short interval can land on the same authored foam texels.
        // Under a fixed camera, allow several actual drawn phases before failure.
        var changes = 0;
        for (var pass = 0; pass < 4 && changes < 10; pass++)
        {
            for (var i = 0; i < 8; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            using var second = GetViewport().GetTexture().GetImage();
            changes = ChangedWater(first, second);
        }
        int ChangedWater(Image before, Image after)
        {
            var changed = 0;
            foreach (var shape in masks)
            {
                var left = Math.Max(0, (int)Mathf.Floor(shape.Min(point => point.X)));
                var right = Math.Min(before.GetWidth(), (int)Mathf.Ceil(shape.Max(point => point.X)));
                var top = Math.Max(0, (int)Mathf.Floor(shape.Min(point => point.Y)));
                var bottom = Math.Min(before.GetHeight(), (int)Mathf.Ceil(shape.Max(point => point.Y)));
                for (var y = top; y < bottom; y++)
                for (var x = left; x < right; x++)
                {
                    if (!Geometry2D.IsPointInPolygon(new Vector2(x + .5f, y + .5f), shape)) continue;
                    var a = before.GetPixel(x, y);
                    var b = after.GetPixel(x, y);
                    if (a.R <= .14f && b.R <= .14f && a.B > a.R + .07f && b.B > b.R + .07f
                        && Mathf.Abs(a.B - b.B) > .009f) changed++;
                }
            }
            return changed;
        }
        if (changes < 10 || battle.DisplayedRevision != 0)
            throw new InvalidOperationException($"The shaded bridge apertures should show real changing water texels without a new action, observed {changes}.");
        SaveViewportPng(Path.Combine(_directory, $"native-{++_sequence:000}-shadow-water.png"), checkOpeningSize: true);
        GD.Print($"C01_UNDERBRIDGE_SHARED_FLOW_OK bridges={water.Length} waterTexelsChanged={changes}");
    }

    private async Task CaptureC01Stair(GrayFlagGame game)
    {
        var battle = FindBattleScreen(game) ?? throw new InvalidOperationException("Missing first battle.");
        var board = battle.Board;
        var lower = new Empire.Core.Geometry.Coord(6, 12);
        var upper = new Empire.Core.Geometry.Coord(6, 11);
        var stairs = board.FindChild("Stair_6_12_6_11", true, false) as Node2D
            ?? throw new InvalidOperationException("The west stair must be rendered from the real elevation link.");
        foreach (var tread in stairs.GetChildren().OfType<Polygon2D>().Where(node => node.Name.ToString().StartsWith("Tread_", StringComparison.Ordinal)))
        {
            var center = tread.Polygon.Aggregate(Vector2.Zero, (a, b) => a + b) / tread.Polygon.Length;
            var picked = board.Projection.Pick(board.ToLocal(tread.ToGlobal(center)))?.Cell;
            if (picked != lower && picked != upper) throw new InvalidOperationException("A visible tread has no walkable contact.");
        }

        await CapturePlate("stair-opening");
        await PressOpeningButton(game, "PartyUnit_6");
        GetViewport().GuiReleaseFocus();
        var landing = new BoardCell(lower.X, lower.Y);
        var target = CampaignNavigationPointer.Find(battle, TacticalHit.Ground(landing))
            ?? throw new InvalidOperationException("The paved landing must expose an actual clickable foothold.");
        using (var hover = new InputEventMouseMotion { Position = target, GlobalPosition = target })
            GetViewport().PushInput(hover, true);
        foreach (var pressed in new[] { true, false })
        {
            using var click = new InputEventMouseButton { ButtonIndex = MouseButton.Left, Position = target,
                GlobalPosition = target, Pressed = pressed };
            GetViewport().PushInput(click, true);
        }
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        var route = battle.Selection?.Path ?? [];
        if (battle.DisplayedRevision != 0 || battle.Selection?.Destination != landing ||
            !route.TakeLast(2).SequenceEqual(new[] { new BoardCell(upper.X, upper.Y), landing }))
            throw new InvalidOperationException($"The ridge archer must actually descend the western stair, got {string.Join(",", route)}.");
        await CapturePlate("stair-planned");
        var sampleFoot = OS.GetCmdlineUserArgs().Contains("--capture-c01-step-contact");
        var expectedSupport = OS.GetCmdlineUserArgs().Contains("--check-c01-step-contact");
        var automatic = board.AdvanceAnimationsAutomatically;
        if (sampleFoot) board.AdvanceAnimationsAutomatically = false;
        try
        {
            await PressReviewKey(Key.W);
            if (sampleFoot)
            {
                var start = board.Projection.LogicalCellContact(upper);
                var finish = board.Projection.LogicalCellContact(lower);
                var actor = (Node2D)board.FindChild("Unit_6", true, false);
                var recorded = new HashSet<int>();
                var nonRampSamples = 0;
                var treads = stairs.GetChildren().OfType<Polygon2D>().Where(node => node.Name.ToString().StartsWith("Tread_", StringComparison.Ordinal))
                    .Select(node => node.Polygon.Select(point => board.ToLocal(node.ToGlobal(point))).ToArray()).ToArray();
                for (var frame = 0; frame < 130 && board.IsPresenting; frame++)
                {
                    board.AdvancePresentation(.0125);
                    var foot = actor.GetMeta("logical_contact").AsVector2();
                    var fraction = (foot - start).Dot(finish - start) / start.DistanceSquaredTo(finish);
                    if (Mathf.Abs(foot.X - start.X) < .01f)
                    foreach (var (sample, threshold) in new[] { (1, .22f), (2, .44f), (3, .67f) })
                    {
                        if (fraction < threshold || fraction > threshold + .16f || !recorded.Add(sample))
                            continue;
                        var drawn = actor.Position;
                        var offset = drawn.Y - board.Projection.Project(foot).Y;
                        var onStone = treads.Any(tread => Geometry2D.IsPointInPolygon(drawn, tread));
                        if (Mathf.Abs(offset) > .25f) nonRampSamples++;
                        if (expectedSupport && !onStone)
                            throw new InvalidOperationException($"Animated step {sample} misses its actual stone tread.");
                        GD.Print($"C01_STEP_CONTACT sample={sample} t={fraction} actual={drawn} ramp-offset={offset} on-stone={onStone}");
                        await CapturePlate($"step-contact-{sample}");
                    }
                    await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                }
                if (recorded.Count != 3 || expectedSupport && nonRampSamples < 2)
                    throw new InvalidOperationException("The real stair animation must depart from the old smooth ramp in multiple visible contact samples.");
            }
        }
        finally { board.AdvanceAnimationsAutomatically = automatic; }
        for (var frame = 0; frame < 900 && (battle.IsInputBlocked || board.IsPresenting); frame++)
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        var unit = board.FindChild("Unit_6", true, false) as Node2D;
        if (battle.DisplayedRevision != 1 || unit is null || !unit.Position.IsEqualApprox(board.Projection.CellContact(lower)))
            throw new InvalidOperationException("After a real move, the archer must stand on the projected lower cell contact.");
        var contact = board.Projection.CellContact(lower);
        var screen = board.GetGlobalTransformWithCanvas() * contact;
        using (var mouse = new InputEventMouseMotion { Position = screen, GlobalPosition = screen })
            GetViewport().PushInput(mouse, true);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await CapturePlate("stair-lower");
        GD.Print($"C01_STAIR_TREAD_PATH_AND_LANDING_OK lower={lower} upper={upper} camera={screen}");
        if (OS.GetCmdlineUserArgs().Contains("--check-c01-step-ascent"))
        {
            await PressOpeningButton(game, "EndTurn");
            for (var frame = 0; frame < 1600; frame++)
            {
                if (battle.DisplayedRevision > 2 && !battle.IsInputBlocked && !board.IsPresenting
                    && battle.FindChild("EndTurn", true, false) is Button { Disabled: false }) break;
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            }
            await PressOpeningButton(game, "PartyUnit_6");
            GetViewport().GuiReleaseFocus();
            var top = new BoardCell(upper.X, upper.Y);
            var p = CampaignNavigationPointer.Find(battle, TacticalHit.Ground(top))
                ?? throw new InvalidOperationException("The upper masonry seat must remain selectable.");
            using (var hover = new InputEventMouseMotion { Position = p, GlobalPosition = p })
                GetViewport().PushInput(hover, true);
            foreach (var pressed in new[] { true, false })
            {
                using var click = new InputEventMouseButton { ButtonIndex = MouseButton.Left, Position = p,
                    GlobalPosition = p, Pressed = pressed };
                GetViewport().PushInput(click, true);
            }
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            var climb = battle.Selection?.Path ?? [];
            if (!climb.SequenceEqual(new[] { landing, top }))
                throw new InvalidOperationException($"Expected direct authored stair climb, got {string.Join(",", climb)}.");
            var revision = battle.DisplayedRevision ?? throw new InvalidOperationException("Missing revision.");
            var sampled = false;
            board.AdvanceAnimationsAutomatically = false;
            try
            {
                await PressReviewKey(Key.W);
                for (var frame = 0; frame < 100 && board.IsPresenting; frame++)
                {
                    board.AdvancePresentation(.0125);
                    var climbing = (Node2D)board.FindChild("Unit_6", true, false);
                    var foot = climbing.GetMeta("logical_contact").AsVector2();
                    var delta = climbing.Position.Y - board.Projection.Project(foot).Y;
                    if (!sampled && Mathf.Abs(delta) > 1f)
                    {
                        sampled = true;
                        await CapturePlate("step-ascent");
                        GD.Print($"C01_STAIR_ASCENT_FOOT_OK logical={foot} ramp-offset={delta}");
                    }
                    await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                }
            }
            finally { board.AdvanceAnimationsAutomatically = automatic; }
            for (var frame = 0; frame < 300 && (battle.IsInputBlocked || board.IsPresenting); frame++)
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            if (!sampled || battle.DisplayedRevision != revision + 1
                || board.FindChild("Unit_6", true, false) is not Node2D stood
                || !stood.Position.IsEqualApprox(board.Projection.CellContact(upper)))
                throw new InvalidOperationException("The actual climb must plant on the treads and stop at the upper cell.");
            await CapturePlate("stair-upper-again");
        }
    }

    private async Task CaptureEpilogue(GrayFlagGame game)
    {
        await PressOpeningButton(game, "ContinueCampaign");
        var screen = game.GetChildren().OfType<StoryScreen>().Single();
        var text = GodotTextCatalog.LoadSimplifiedChinese();
        foreach (var (index, key) in new[] { (0,"opposing-border-orders"), (1,"evidence-and-decision") })
        {
            if (index > 0) await PressOpeningButton(game, "StoryPrimary");
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            var lit = !OS.GetCmdlineUserArgs().Contains("--unlit-landing");
            var expected = text.Format($"story.c01.aftermath-01.beat.{key}.{(lit ? "reply" : "text")}");
            var backdrop = (TextureRect)screen.FindChild("CampaignBackdrop", true, false);
            if (backdrop.Material is not ShaderMaterial material
                || material.GetShaderParameter("beacon").AsBool() != lit || !material.GetShaderParameter("evening").AsBool())
                throw new InvalidOperationException("The post-battle plate must restore the actual beacon at dusk.");
            if (screen.PresentedId != "c01/aftermath-01" || screen.BeatIndex != index
                || screen.PresentedStory?.Text != expected || !screen.IsVisibleInTree())
                throw new InvalidOperationException("The resumed campaign must acknowledge the real crossing.");
            SaveViewportPng(Path.Combine(_directory, $"native-{++_sequence:000}-roll-call.png"), checkOpeningSize: true);
            GD.Print($"C01_REVIEW_READY stage=roll-call beat={index} witness={expected}");
        }
    }

    private async Task CaptureFerry(GrayFlagGame game)
    {
        var battle = FindBattleScreen(game) ?? throw new InvalidOperationException("The C01 battle screen is not mounted.");
        var board = battle.Board;
        FerryLantern Beacon() => board.FindChild("FerryLantern", true, false) as FerryLantern
            ?? throw new InvalidOperationException("The ferry landing must have a signal lantern.");
        var checkLifetime = OS.GetCmdlineUserArgs().Contains("--check-c01-ferry-texture-lifetime");
        (ulong Lamp, ulong Glow, ulong Cloth) Textures()
        {
            var beacon = Beacon();
            return (beacon.GetNode<Sprite2D>("AuthoredLantern").Texture.GetInstanceId(),
                beacon.GetNode<Sprite2D>("AuthoredIgnition").Texture.GetInstanceId(), beacon.AnswerCloth.GetInstanceId());
        }
        var stock = checkLifetime ? Textures() : default;
        void CollectManaged()
        {
            if (!checkLifetime) return;
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
        async Task Settle(long minimumRevision)
        {
            for (var frame = 0; frame < 720; frame++)
            {
                if (!battle.IsInputBlocked && !board.IsPresenting && battle.DisplayedRevision >= minimumRevision
                    && battle.FindChild("EndTurn", true, false) is Button { Disabled: false }
                    && battle.Selection?.Kind == TacticalSelectionKind.Idle) return;
                if (board.IsPresenting) board.AdvancePresentation(.25);
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            }
            throw new InvalidOperationException($"Player input failed to return after revision {minimumRevision}, actual {battle.DisplayedRevision}.");
        }
        async Task Record(string stage)
        {
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            SaveViewportPng(Path.Combine(_directory, $"native-{++_sequence:000}-{stage}.png"), checkOpeningSize: true);
            GD.Print($"C01_REVIEW_READY stage={stage} revision={battle.DisplayedRevision} lit={Beacon().Lit} actors={board.RenderedUnitCount}");
        }
        async Task Approach(BoardCell stop, params Key[] route)
        {
            await PressOpeningButton(game, "PartyUnit_3");
            if (battle.SelectedUnitId != 3)
                throw new InvalidOperationException("The real party card did not select Elin.");
            GetViewport().GuiReleaseFocus();
            foreach (var key in route) await PressReviewKey(key);
            await PressReviewKey(Key.Enter);
            if (battle.Selection?.Destination != stop || Beacon().Lit)
                throw new InvalidOperationException($"Expected the unlit lamp and Elin's destination preview at {stop}, actual {battle.Selection?.Destination}.");
        }

        void CheckOutcome(bool expected)
        {
            if (!OS.GetCmdlineUserArgs().Contains("--check-c01-ferry-outcome-hud")) return;
            var tactical = battle.GetNode<Empire.Presentation.Tactical.TacticalHud>("TacticalHud");
            var line = tactical.Projection?.Sections.Single(section => section.Key == "objectives").Rows
                .SingleOrDefault(row => row.Key == "scenario-hint:light-ferry:outcome");
            if (expected
                ? line?.Label != GodotTextCatalog.LoadSimplifiedChinese().Format("battle.signal.ferry_answered")
                : line is not null)
                throw new InvalidOperationException($"Persistent ferry outcome should be {expected} at revision {battle.DisplayedRevision}.");
            GD.Print($"C01_PERSISTENT_FERRY_REPLY_OK expected={expected} revision={battle.DisplayedRevision}");
        }
        var checkoutCrossing = OS.GetCmdlineUserArgs().Contains("--capture-ferry-crossing");
        async Task CommitCrossingLeg(string leg, long minimumRevision)
        {
            if (!checkoutCrossing)
            {
                await PressReviewKey(Key.W);
                await Settle(minimumRevision);
                return;
            }
            var boardCamera = board.GetGlobalTransformWithCanvas();
            var automatic = board.AdvanceAnimationsAutomatically;
            try
            {
                board.AdvanceAnimationsAutomatically = false;
                await PressReviewKey(Key.W);
                var sample = 0;
                Vector2? previous = null;
                for (var frame = 0; frame < 90 && board.IsPresenting; frame++)
                {
                    board.AdvancePresentation(.025);
                    if (board.FindChild("Unit_3", true, false) is not Node2D elin)
                        throw new InvalidOperationException("Elin should remain rendered throughout the actual bridge crossing.");
                    var contact = elin.GetMeta("logical_contact").AsVector2();
                    if (previous is { } prior && prior.IsEqualApprox(contact))
                        continue;
                    previous = contact;
                    if (!board.GetGlobalTransformWithCanvas().IsEqualApprox(boardCamera))
                        throw new InvalidOperationException("Bridge review must use a fixed battlefield camera throughout movement.");
                    await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                    SaveViewportPng(Path.Combine(_directory, $"native-{++_sequence:000}-{leg}-{++sample:00}.png"), checkOpeningSize: true);
                    var hull = elin.GetNode<Sprite2D>("AuthoredSprite");
                    GD.Print($"C01_CROSSING_FRAME leg={leg} sample={sample} foot={contact} z={elin.ZIndex} pose={hull.GetMeta("frame", -1)}");
                }
                if (sample < 5)
                    throw new InvalidOperationException("Expected a continuous sequence of distinct, actually travelled foot contacts.");
            }
            finally { board.AdvanceAnimationsAutomatically = automatic; }
            await Settle(minimumRevision);
        }
        await Approach(new BoardCell(9, 15), Key.W, Key.D, Key.D);
        await CommitCrossingLeg("west-to-bridge", 1);
        if (Beacon().Lit) throw new InvalidOperationException("The bridge is not the east landing.");
        await PressOpeningButton(game, "EndTurn");
        await Settle(3);
        await Approach(new BoardCell(11, 15), Key.D, Key.D);
        var revision = battle.DisplayedRevision ?? throw new InvalidOperationException("Missing C01 revision.");
        var actors = board.ProjectionUnitCount;
        var action = GodotTextCatalog.LoadSimplifiedChinese().Format("battle.hint.c01_01.ferry.wait");
        if (!battle.FindChildren("*", "Button", true, false).OfType<Button>()
            .Any(b => b.IsVisibleInTree() && !b.Disabled && b.Text == action
                && b.Icon?.ResourcePath == "res://assets/ruins-c01/imagegen/ferry-hud.png"))
            throw new InvalidOperationException("The signal must be readable before committing the stop.");
        if (OS.GetCmdlineUserArgs().Contains("--check-c01-ferry-arrival-guide"))
        {
            var phrase = GodotTextCatalog.LoadSimplifiedChinese().Format("battle.hint.c01_01.ferry.arrival");
            var hud = battle.GetNode<Empire.Presentation.Tactical.TacticalHud>("TacticalHud");
            if (Beacon().Lit || hud.Projection?.Hint != phrase ||
                hud.FindChild("SelectionHint", true, false) is not Label { Visible: true } cue || cue.Text != phrase)
                throw new InvalidOperationException("The uncommitted landing must explain the real trigger before lighting the lamp.");
            GD.Print("C01_FERRY_ARRIVAL_GUIDE_PREVIEW_WITHOUT_LIGHT_OK");
        }
        CheckOutcome(false);
        if (checkLifetime && Textures() != stock)
            throw new InvalidOperationException("Unlit art changed identity during actual crossing receipts.");
        CollectManaged();
        await Record("ferry-preview");
        if (checkoutCrossing)
            await CommitCrossingLeg("bridge-to-east", revision + 1);
        else if (OS.GetCmdlineUserArgs().Contains("--capture-ferry-animation"))
        {
            var automatic = board.AdvanceAnimationsAutomatically;
            var litFrame = false;
            var answerFrame = false;
            board.AdvanceAnimationsAutomatically = false;
            try
            {
                await PressReviewKey(Key.W);
                for (var frame = 0; frame < 160 && board.IsPresenting; frame++)
                {
                    board.AdvancePresentation(.025);
                    if (!litFrame && Beacon().Lit && board.RenderedUnitCount == actors)
                    {
                        await Record("ferry-kindled");
                        litFrame = true;
                    }
                    if (!answerFrame && board.FindChild("FerryAnswerCloth", true, false) is Sprite2D cloth
                        && cloth.Texture is not null && cloth.Scale.X > cloth.Scale.Y * .72f && cloth.Modulate.A > .6f)
                    {
                        await Record("ferry-lowers-bow");
                        answerFrame = true;
                    }
                    await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                }
            }
            finally { board.AdvanceAnimationsAutomatically = automatic; }
            if (!litFrame || !answerFrame)
                throw new InvalidOperationException("Capture must see the lamp ignite and the living archer answer before settlement.");
        }
        else await PressReviewKey(Key.W);
        await Settle(revision + 1);
        if (!Beacon().Lit || board.ProjectionUnitCount != actors - 1 || board.RenderedUnitCount != board.ProjectionUnitCount)
            throw new InvalidOperationException("The lantern should be lit and the sentry should lay down his bow.");
        CheckOutcome(true);
        var litStock = checkLifetime ? Textures() : default;
        if (checkLifetime && (litStock.Lamp == stock.Lamp || litStock.Glow != stock.Glow || litStock.Cloth != stock.Cloth))
            throw new InvalidOperationException("Lighting the ferry must switch only the lamp frame.");
        CollectManaged();
        await Record("ferry-answered");
        var feedback = battle.GetNode<PanelContainer>("FeedbackPanel");
        if (feedback.IsVisibleInTree() && battle.FindChild("OrderTray", true, false) is Control tray
            && feedback.GetGlobalRect().Intersects(tray.GetGlobalRect()))
            throw new InvalidOperationException("The action receipt obscures the command tray.");
        await PressOpeningButton(game, "Undo");
        await Settle(revision + 2);
        if (Beacon().Lit || board.ProjectionUnitCount != actors)
            throw new InvalidOperationException("Undo should restore the sentry and extinguish the lantern.");
        CheckOutcome(false);
        await Record("ferry-restored");
        if (checkLifetime)
        {
            if (Textures() != stock) throw new InvalidOperationException("Undo must restore the same unlit frame.");
            CollectManaged();
            await Approach(new BoardCell(11, 15), Key.D, Key.D);
            await PressReviewKey(Key.W);
            await Settle(revision + 3);
            if (!Beacon().Lit || Textures() != litStock || board.ProjectionUnitCount != actors - 1)
                throw new InvalidOperationException("Lighting again must use the same authored resources and canonical response.");
            await Record("ferry-relit");
            GD.Print("C01_FERRY_RESOURCES_STABLE_THROUGH_REPROJECT_COLLECT_UNDO_RELIGHT");
        }
    }

    private async Task PressReviewKey(Key key)
    {
        foreach (var pressed in new[] { true, false })
        {
            using var input = new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = pressed };
            GetViewport().PushInput(input, true);
        }
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    private async Task PressOpeningButton(Node root, string name)
    {
        if (root.FindChild(name, true, false) is not Button { Disabled: false } button || !button.IsVisibleInTree())
            throw new InvalidOperationException("Opening button is not available: " + name);
        button.GrabFocus();
        if (!button.HasFocus())
            throw new InvalidOperationException("Opening button did not receive focus: " + name);
        var activations = 0;
        void Pressed() => activations++;
        button.Pressed += Pressed;
        foreach (var pressed in new[] { true, false })
        {
            using var input = new InputEventKey { Keycode = Key.Enter, PhysicalKeycode = Key.Enter, Pressed = pressed };
            GetViewport().PushInput(input, true);
        }
        button.Pressed -= Pressed;
        if (activations != 1)
            throw new InvalidOperationException("Opening button must activate exactly once: " + name);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    private static int? PositiveCaptureArgument(string name)
    {
        var argument = OS.GetCmdlineUserArgs().SingleOrDefault(candidate => candidate == name
            || candidate.StartsWith(name + "=", StringComparison.Ordinal));
        if (argument is null)
            return null;
        if (!argument.StartsWith(name + "=", StringComparison.Ordinal)
            || !int.TryParse(argument[(name.Length + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out var value)
            || value <= 0)
            throw new InvalidOperationException($"{name} requires a positive integer: {name}=<count>.");
        return value;
    }

    public override void _Input(InputEvent input)
    {
        if (OS.GetCmdlineUserArgs().Contains("--journal-ui-fixture")
            && input is InputEventKey { Pressed: true, Echo: false } fixtureKey && fixtureKey.Keycode is Key.F6 or Key.F7
            && FindBattleScreen(this) is { } battle)
        {
            if (_journalFixtureReceipts == 0)
            {
                var marker = new Label { Text = "战报测试夹具 · 合成回执 · 非实际战绩", Position = new Vector2(340, 62), ZIndex = 4096 };
                marker.AddThemeColorOverride("font_color", Colors.White);
                marker.AddThemeColorOverride("font_shadow_color", Colors.Black);
                marker.AddThemeConstantOverride("shadow_outline_size", 4);
                AddChild(marker);
                GetWindow().Title = "Empire JOURNAL UI FIXTURE — F7 long log / F6 append receipt";
                if (battle.FindChild("BattleLogDialog", true, false) is Window journal)
                    journal.WindowInput += journalInput =>
                    {
                        if (journalInput is InputEventKey { Pressed: true, Echo: false, Keycode: Key.F6 })
                        {
                            _Input(journalInput);
                            journal.SetInputAsHandled();
                        }
                    };
            }
            var count = fixtureKey.Keycode == Key.F7 ? 60 : 1;
            for (var i = 0; i < count; i++)
                battle.AppendMessage($"测试回执 {++_journalFixtureReceipts:D2} · 边境弓手 → 军团盾卫：这是用于检查换行、历史阅读和新回执跟随的合成记录，不代表实际攻击或通关。");
            GetViewport().SetInputAsHandled();
            return;
        }

        if (input is InputEventKey { Pressed: true, Echo: false, Keycode: Key.F10 or Key.F11 } performanceKey
            && !_samplingFrames && !_capturing && !_motionCapturing
            && _miniaturePreset is { } preset && FindMiniature(this) is { } miniature)
        {
            if (performanceKey.Keycode == Key.F10)
                SampleMiniature(miniature, preset);
            else
            {
                var next = preset switch
                {
                    MiniatureRenderPreset.Reference => MiniatureRenderPreset.NoMsaa,
                    MiniatureRenderPreset.NoMsaa => MiniatureRenderPreset.NoShadowsDiagnostic,
                    _ => MiniatureRenderPreset.Reference
                };
                miniature.ApplyRenderPreset(next);
                _miniaturePreset = next;
                GD.Print($"Miniature performance preset: {next}.");
            }
            GetViewport().SetInputAsHandled();
        }
        if (input is InputEventKey { Pressed: true, Echo: false, Keycode: Key.F12 } && !_samplingFrames)
            Capture();
        if (input is InputEventKey { Pressed: true, Echo: false, Keycode: Key.F8 } && !_motionCapturing)
        {
            if (_idleCaptureFrames is { } frames)
            {
                if (FindBoard(this) is { IsPresenting: false, ProjectionUnitCount: > 0 } board && board.IsVisibleInTree())
                    CaptureMotion(board, frames, _idleCaptureStride);
                else
                    GD.Print("Native idle capture requires a visible settled board; press F8 again when ready.");
                return;
            }
            _motionArmed = !_motionArmed;
            GD.Print($"Native motion capture armed: {_motionArmed}; next committed transition only.");
        }
    }

    public override void _Process(double delta)
    {
        if (_miniaturePreset is { } preset && FindMiniature(this) is { } miniature && !ReferenceEquals(miniature, _presetBoard))
        {
            miniature.ApplyRenderPreset(preset);
            _presetBoard = miniature;
        }
        if (_motionArmed && !_motionCapturing && FindBoard(this) is { IsPresenting: true } board)
            CaptureMotion(board);
    }

    private static MiniatureBoardView? FindMiniature(Node root) =>
        FindBattleScreen(root)?.FindChild("MiniaturePresentation", true, false) as MiniatureBoardView;

    private async void SampleMiniature(MiniatureBoardView miniature, MiniatureRenderPreset preset)
    {
        const ulong SampleLengthMicroseconds = 5_000_000;
        _samplingFrames = true;
        try
        {
            var frames = new List<(double FrameMs, double DrawCalls, double Primitives)>();
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            var started = Time.GetTicksUsec();
            var previous = started;
            var initialTransform = miniature.Camera.GlobalTransform;
            var initialZoom = miniature.Camera.Size;
            var initialSize = GetViewport().GetVisibleRect().Size;
            var motion = false;
            while (previous - started < SampleLengthMicroseconds)
            {
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                if (!GodotObject.IsInstanceValid(miniature) || !miniature.IsInsideTree()
                    || !ReferenceEquals(miniature, FindMiniature(this)) || GetViewport().GetVisibleRect().Size != initialSize)
                    throw new IOException("Performance sample interrupted by a board or viewport change.");
                motion |= miniature.Camera.GlobalTransform != initialTransform || miniature.Camera.Size != initialZoom;
                var now = Time.GetTicksUsec();
                frames.Add(((now - previous) / 1000.0,
                    Performance.GetMonitor(Performance.Monitor.RenderTotalDrawCallsInFrame),
                    Performance.GetMonitor(Performance.Monitor.RenderTotalPrimitivesInFrame)));
                previous = now;
            }

            var sorted = frames.Select(frame => frame.FrameMs).Order().ToArray();
            double Percentile(double fraction) => sorted[Math.Clamp((int)Math.Ceiling(fraction * sorted.Length) - 1, 0, sorted.Length - 1)];
            var result = new
            {
                preset = preset.ToString(),
                viewport = new
                {
                    width = initialSize.X,
                    height = initialSize.Y
                },
                seconds = (previous - started) / 1_000_000.0,
                frameCount = frames.Count,
                cameraChanged = motion,
                frameTimeMs = new
                {
                    median = Percentile(.50),
                    p95 = Percentile(.95)
                },
                samples = frames.Select(frame => new { frameMs = frame.FrameMs, drawCalls = frame.DrawCalls, primitives = frame.Primitives }).ToArray()
            };
            var path = Path.Combine(_directory, $"miniature-perf-{++_frameSampleSequence:000}.json");
            File.WriteAllText(path, System.Text.Json.JsonSerializer.Serialize(result, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
            GD.Print($"Miniature performance: {path}; {result.frameCount} frames; p95 {result.frameTimeMs.p95:F1} ms; cameraChanged={motion}.");
        }
        catch (Exception error) { GD.PushError(error.ToString()); }
        finally { _samplingFrames = false; }
    }

    private static BattleScreen? FindBattleScreen(Node node)
    {
        if (node is BattleScreen battle)
            return battle;
        foreach (var child in node.GetChildren())
            if (FindBattleScreen(child) is { } found)
                return found;
        return null;
    }

    // Verification only: observe actual rendered frames, never advance the battle or its clock.
    private async void CaptureMotion(BoardView board, int? frameLimit = null, int stride = 1)
    {
        _motionArmed = false;
        _motionCapturing = true;
        var mode = frameLimit is null ? "motion" : "idle";
        var directory = Path.Combine(_directory, $"{mode}-{DateTime.UtcNow:yyyyMMdd-HHmmss}-{++_motionSequence:000}");
        var identity = board.PresentationIdentity;
        var started = Time.GetTicksMsec();
        long observedFrames = 0;
        long bufferedBytes = 0;
        var frames = new List<(Image Image, string Trace)>();
        try
        {
            var projection = board.GetNodeOrNull<Node2D>("CanonicalProjection");
            Directory.CreateDirectory(directory);
            while (true)
            {
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                observedFrames++;
                if (!GodotObject.IsInstanceValid(this) || !IsInsideTree()
                    || !GodotObject.IsInstanceValid(board) || !board.IsInsideTree() || board.IsExiting
                    || board.IsQueuedForDeletion() || !ReferenceEquals(FindBoard(this), board))
                    throw new IOException("Motion capture aborted: the board was retired or replaced; no mixed sequence saved.");
                if (frameLimit is not null && (board.IsPresenting || !board.IsVisibleInTree()
                    || !ReferenceEquals(projection, board.GetNodeOrNull<Node2D>("CanonicalProjection"))))
                    throw new IOException("Idle capture aborted: the board changed, became hidden or began a transition; no mixed sequence saved.");
                if (board.PresentationIdentity is not null && !ReferenceEquals(identity, board.PresentationIdentity))
                    throw new IOException("Motion capture aborted: another transition began before readback settled; no mixed sequence saved.");
                if (observedFrames % stride != 0)
                    continue;
                var size = GetViewport().GetVisibleRect().Size;
                var requiredBytes = (long)size.X * (long)size.Y * 4;
                if (bufferedBytes + requiredBytes > 256L * 1024 * 1024)
                    throw new IOException("Motion capture aborted: 256 MiB frame budget reached; no incomplete sequence saved.");
                var image = GetViewport().GetTexture().GetImage();
                frames.Add((image, "")); // Own immediately, including if tracing throws below.
                bufferedBytes += requiredBytes;
                var actors = board.GetNode<Node2D>("CanonicalProjection").GetChildren().OfType<Node2D>()
                    .Where(node => node.HasMeta("unit_id")).Select(node =>
                    {
                        var sprite = node.GetNode<Sprite2D>("AuthoredSprite");
                        return new
                        {
                            id = node.GetMeta("unit_id").AsInt32(),
                            art = sprite.GetMeta("art_identity").AsString(),
                            mirrored = sprite.Scale.X < 0,
                            scale = new[] { sprite.Scale.X, sprite.Scale.Y },
                            position = new[] { node.Position.X, node.Position.Y },
                            supportPlane = node.HasMeta("logical_contact")
                                ? new[] { board.Projection.Project(node.GetMeta("logical_contact").AsVector2()).X,
                                    board.Projection.Project(node.GetMeta("logical_contact").AsVector2()).Y } : null,
                            frame = sprite.HasMeta("frame") ? sprite.GetMeta("frame").AsInt32() : 0,
                            offset = new[] { sprite.Offset.X, sprite.Offset.Y }
                        };
                    }).ToArray();
                frames[^1] = (image, System.Text.Json.JsonSerializer.Serialize(new
                {
                    captureMode = mode,
                    observedFrame = observedFrames,
                    processFrame = Engine.GetProcessFrames(),
                    captureStride = stride,
                    elapsedMs = Time.GetTicksMsec() - started,
                    presenting = board.IsPresenting,
                    actors
                }));
                if (frameLimit is { } count ? frames.Count == count : !board.IsPresenting)
                    break;
            }
            // Compress only after observation ends: PNG compression must not consume captured animation frames.
            for (var frame = 0; frame < frames.Count; frame++)
            {
                var path = Path.Combine(directory, $"frame-{frame:000}.png");
                if (frames[frame].Image.SavePng(path) != Error.Ok)
                    throw new IOException($"Motion capture failed: {path}");
                File.WriteAllText(Path.ChangeExtension(path, ".json"), frames[frame].Trace);
            }
            GD.Print($"Native {mode} capture complete: {directory}; {frames.Count} saved frames over {observedFrames} rendered frames, stride {stride}. Readback may affect frame pacing; timestamps are observations, not a performance benchmark.");
        }
        catch (Exception error) { GD.PushError(error.ToString()); }
        finally { foreach (var frame in frames) frame.Image.Dispose(); _motionCapturing = false; }
    }

    private static BoardView? FindBoard(Node root)
    {
        if (root is BoardView board)
            return board;
        foreach (var child in root.GetChildren())
            if (FindBoard(child) is { } found)
                return found;
        return null;
    }

    private static object TraceSprite(Sprite2D sprite)
    {
        using var image = SpriteShadows.ReadFrame(sprite.Texture);
        var left = image.GetWidth();
        var top = image.GetHeight();
        var right = -1;
        var bottom = -1;
        for (var y = 0; y < image.GetHeight(); y++)
            for (var x = 0; x < image.GetWidth(); x++)
                if (image.GetPixel(x, y).A >= .05f)
                {
                    left = Math.Min(left, x);
                    top = Math.Min(top, y);
                    right = Math.Max(right, x);
                    bottom = Math.Max(bottom, y);
                }
        var bounds = new Rect2(left, top, right - left + 1, bottom - top + 1);
        var offset = sprite.Offset - (sprite.Centered ? sprite.Texture.GetSize() / 2 : Vector2.Zero);
        var transform = sprite.GetGlobalTransformWithCanvas();
        var points = new[] { bounds.Position, bounds.Position + new Vector2(bounds.Size.X, 0),
            bounds.End, bounds.Position + new Vector2(0, bounds.Size.Y) }
            .Select(point => transform * (point + offset)).ToArray();
        return new
        {
            textureSize = new[] { image.GetWidth(), image.GetHeight() },
            atlasRegion = sprite.Texture is AtlasTexture atlas ? new[] { atlas.Region.Position.X, atlas.Region.Position.Y, atlas.Region.Size.X, atlas.Region.Size.Y } : null,
            scale = new[] { sprite.Scale.X, sprite.Scale.Y },
            canvasAxisLengths = new[] { transform.X.Length(), transform.Y.Length() },
            alphaBounds = new[] { bounds.Position.X, bounds.Position.Y, bounds.Size.X, bounds.Size.Y },
            // This is the unoccluded draw extent; neighboring figures and walls may cover it.
            alphaScreenBounds = new[] { points.Min(point => point.X), points.Min(point => point.Y),
                points.Max(point => point.X) - points.Min(point => point.X), points.Max(point => point.Y) - points.Min(point => point.Y) }
        };
    }

    private void SaveViewportPng(string path, bool checkOpeningSize)
    {
        using var image = GetViewport().GetTexture().GetImage();
        if (checkOpeningSize && image.GetSize() != _openingSize)
            throw new InvalidOperationException($"Expected the actual native {_openingSize} viewport, got {image.GetSize()}.");
        var error = image.SavePng(path);
        if (error != Error.Ok)
            throw new IOException($"Native capture failed: {path}, {error}");
        GD.Print($"Native viewport captured: {path} ({image.GetWidth()}×{image.GetHeight()}).");
    }

    private async void Capture(bool quitAfter = false)
    {
        if (_capturing || _directory.Length == 0)
            return;
        _capturing = true;
        try
        {
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            var fps = Performance.GetMonitor(Performance.Monitor.TimeFps);
            var processMilliseconds = Performance.GetMonitor(Performance.Monitor.TimeProcess) * 1000;
            var drawCalls = Performance.GetMonitor(Performance.Monitor.RenderTotalDrawCallsInFrame);
            var nodes = Performance.GetMonitor(Performance.Monitor.ObjectNodeCount);
            if (quitAfter && (FindBattleScreen(this) is not { DisplayedRevision: 0 } battle
                || battle.Board is not { ProjectionUnitCount: > 0, IsPresenting: false }))
                throw new InvalidOperationException("Expected a settled, untouched C01 opening.");
            var path = Path.Combine(_directory, $"native-{++_sequence:000}.png");
            SaveViewportPng(path, checkOpeningSize: quitAfter);
            GD.Print($"Native frame observation before readback: {fps:F1} FPS, process {processMilliseconds:F2} ms, "
                + $"draw calls {drawCalls}, scene nodes {nodes}.");
            if (quitAfter)
            {
                GetTree().Quit(0);
                return;
            }
            if (FindBoard(this) is { ProjectionUnitCount: > 0 } board)
            {
                GD.Print($"Native surface geometry: {board.Projection.Triangles.Count} source triangles, "
                    + $"{board.Projection.DepthPatches.Count} clipped patches, {board.Projection.DepthPartitions.Count} depth partitions.");
                var figures = board.GetNode<Node2D>("CanonicalProjection").GetChildren().OfType<Node2D>()
                    .Where(node => node.HasMeta("unit_id"))
                    .Select(node => new
                    {
                        id = node.GetMeta("unit_id").AsInt32(),
                        type = node.GetMeta("unit_type").AsString(),
                        x = node.GetGlobalTransformWithCanvas().Origin.X,
                        y = node.GetGlobalTransformWithCanvas().Origin.Y,
                        art = node.GetNode<Sprite2D>("AuthoredSprite").GetMeta("art_identity").AsString(),
                        source = TraceSprite(node.GetNode<Sprite2D>("AuthoredSprite")),
                        figure = TraceSprite(node.GetNode<Sprite2D>("AuthoredSprite/SourceSpriteShadows"))
                    }).ToArray();
                File.WriteAllText(Path.ChangeExtension(path, ".actors.json"),
                    System.Text.Json.JsonSerializer.Serialize(figures, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
            }
        }
        catch (Exception error)
        {
            GD.PushError(error.ToString());
            if (quitAfter)
                GetTree().Quit(1);
        }
        finally { _capturing = false; }
    }
}
