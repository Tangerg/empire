using System.Text.Json.Nodes;
using Empire.Application;
using Empire.Core.Determinism;
using Empire.Core.Engine;
using Empire.Localization;
using Godot;

namespace Empire.Presentation.Tactical;

/// <summary>Optional C01 header chrome must leave default rows, controls and intents unchanged.</summary>
public partial class C01HudProfileChecks : Node
{
    private int assertions;
    private void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
        assertions++;
    }
    public override async void _Ready()
    {
        try
        {
            var engine = new BattleEngine(PresentationJson.Load<JsonArray>("res://data/content-packs.json"));
            var text = GodotTextCatalog.LoadSimplifiedChinese();
            var presentation = BattleTextChecks.Session(engine, text);
            var art = TacticalHudArt.Load(AssetCatalog.Load(), PortraitCatalogResources.Load());
            var levels = PresentationJson.Load<JsonArray>("res://data/grayflag-campaign-levels.json").OfType<JsonObject>().ToArray();
            foreach (var level in levels.Skip(1))
            {
                var profile = TacticalHudPresentation.Resolve(TerrainChecks.Scene(level));
                Require(profile == TacticalHudPresentation.Default, "Only C01 may select alternate header chrome");
                var session = new GrayFlagSession(new(engine, presentation, new JsonArray()), level);
                var unit = session.Snapshot()["units"]!.AsArray().OfType<JsonObject>().First(u => u["owner"]!.GetValue<int>() == 1);
                foreach (var selection in new[] { new TacticalSelection(), new TacticalSelection { Kind = TacticalSelectionKind.Unit, UnitId = unit["id"]!.GetValue<int>() } })
                {
                    var projection = session.ProjectHud(new(0, 0), selection, null, selection.UnitId, false);
                    foreach (var width in new[] { 960, 1180 })
                    {
                        GetWindow().Size = new(width, 760);
                        var original = await Mount(projection, art, null);
                        var expected = Snapshot(original);
                        RemoveChild(original);
                        original.Free();
                        var configured = await Mount(projection, art, profile);
                        Require(expected == Snapshot(configured), $"Default chrome, geometry and text changed: {level["id"]}/{width}/{selection.UnitId}");
                        Require(configured.FindChild("objectives", true, false)!.GetChildren().OfType<Button>().Single().ButtonPressed,
                            "Classic objective expansion default must not change");
                        RemoveChild(configured);
                        configured.Free();
                    }
                }
            }
            var opening = levels[0];
            var c01 = new GrayFlagSession(new(engine, presentation, new JsonArray()), opening);
            var c01Profile = TacticalHudPresentation.Resolve(TerrainChecks.Scene(opening));
            var c01Scene = TerrainChecks.Scene(opening);
            Require(c01Profile.PartyAlignedReceipts && c01Profile.TerrainContext && c01Profile.InlaidChrome, "The western fantasy opening opts into the new contextual HUD.");
            foreach (var id in new[] { "c02-sector-1", "c03-northern-road" })
                Require(TacticalHudPresentation.Resolve(AuthoredScene.Load($"res://data/scenes/{id}.json")) is { PartyAlignedReceipts: false, TerrainContext: false, InlaidChrome: false },
                    "The paused scripts retain their existing chrome.");
            var c01Art = TacticalHudArt.Load(AssetCatalog.Load(actorArtPath: c01Scene.ActorArtPath),
                PortraitCatalogResources.Load(), c01Profile.IconOverridesPath);
            Require(c01Art.Icon("ability:wait") is not null, "The native C01 wait order has authored icon art");
            var stateBefore = EcmaJson.Stringify(c01.Snapshot());
            var rows = c01.ProjectHud(new(4, 0), new(), null, null, false);
            var incomeHint = rows.Sections.Single(section => section.Key == "crown").Rows.Single(row => row.Key == "accounts").Hint;
            Require(incomeHint.Contains("莱娅", StringComparison.Ordinal) && incomeHint.Contains("指挥点", StringComparison.Ordinal),
                "The opening accounts hint names the actual active commander's round grant.");
            foreach (var size in new[] { new Vector2I(960, 640), new Vector2I(968, 640), new Vector2I(1180, 760), new Vector2I(1920, 1080) })
            {
                GetWindow().Size = size;
                var hud = await Mount(rows, c01Art, c01Profile);
                Require(hud.FindChildren("*", "Label", true, false).OfType<Label>().Any(label =>
                    label.TooltipText == incomeHint && label.MouseFilter != Control.MouseFilterEnum.Ignore),
                    "Round income is reachable from the real accounts label without adding HUD chrome.");
                var objectives = (VBoxContainer)hud.FindChild("objectives", true, false);
                var toggle = objectives.GetChildren().OfType<Button>().Single();
                Require(toggle.ButtonPressed && objectives.GetNode<Control>("Content").Visible, "C01 starts with visible actionable objectives");
                toggle.GrabFocus();
                SendEnter();
                await Frames();
                Require(!toggle.ButtonPressed && !objectives.GetNode<Control>("Content").Visible, "C01 objectives can still collapse");
                Require(hud.FindChildren("*", "Label", true, false).OfType<Label>().Any(l => l.IsVisibleInTree() && l.Text == rows.Sections.Single(s => s.Key == "objectives").Rows.Single(r => r.Key == "failure:primary").Label), "Failure condition remains visible while objectives are collapsed");
                Require(toggle.Text.Contains("0/2", StringComparison.Ordinal), "Compact summary preserves live aggregate progress");
                var summary = rows.Sections.Single(section => section.Key == "objectives").Rows.First(row => row.Hint.Length > 0 && row.Intent is null);
                Require(objectives.GetNode<Label>("PrimaryObjectiveSummary").Text == summary.Hint
                    && !toggle.Text.Contains(summary.Hint, StringComparison.Ordinal),
                    "C01 shows the objective and its live progress on distinct, readable lines.");
                Require(!hud.GetNode<Control>("crownPlate").GetGlobalRect().Intersects(hud.GetNode<Control>("objectivesPlate").GetGlobalRect()),
                    "C01 stacked headers must not cover each other.");
                CheckBounds(hud, size);
                GD.Print($"C01_HEADER_BOUNDS {size} crown={hud.GetNode<Control>("crownPlate").GetGlobalRect()} objectives={hud.GetNode<Control>("objectivesPlate").GetGlobalRect()}");
                toggle.GrabFocus();
                SendEnter();
                await Frames();
                Require(toggle.ButtonPressed && objectives.GetNode<Control>("Content").Visible, "Keyboard expands objectives");
                var villageRow = rows.Sections.Single(section => section.Key == "objectives").Rows.Single(row =>
                    row.Intent is { Kind: TacticalHudIntentKind.FocusObjective, Key: "village-control" });
                var locate = objectives.FindChildren("*", "Button", true, false).OfType<Button>()
                    .Single(button => button.Text == villageRow.Label);
                Require(locate.IsVisibleInTree() && !locate.Disabled,
                    "The current village-control objective remains visible and actionable after expansion");
                TacticalHudIntent? emitted = null;
                hud.IntentRequested += intent => emitted = intent;
                locate.GrabFocus();
                SendEnter();
                await Frames();
                Require(emitted is { Kind: TacticalHudIntentKind.FocusObjective, Key: "village-control" } && emitted.Stamp == rows.Stamp, "Locate preserves the real revision-bound objective intent");
                toggle.GrabFocus();
                SendEnter();
                await Frames();
                Require(!toggle.ButtonPressed && toggle.HasFocus(), "Collapse retains keyboard disclosure focus");
                CheckBounds(hud, size);
                var members = rows.Party!.ToArray();
                foreach (var member in members)
                {
                    var name = hud.GetNode<Label>($"PartyStrip/PartyUnit_{member.Id}/Content/NamePlate/Name");
                    Require(name.GetThemeFont("font").GetStringSize(name.Text, fontSize: name.GetThemeFontSize("font_size")).X <= name.Size.X,
                        $"Party label {member.Name} must fit at {size} without truncation.");
                }
                var first = members[0];
                var card = hud.GetNode<HBoxContainer>("PartyStrip").GetNode<Button>($"PartyUnit_{first.Id}");
                members[0] = first with { Ready = false, Selected = true, Health = new(first.Health.Value - 1, first.Health.Maximum) };
                var updated = rows with { Party = members };
                hud.Apply(updated);
                await Frames();
                Require(ReferenceEquals(card, hud.GetNode<HBoxContainer>("PartyStrip").GetNode<Button>($"PartyUnit_{first.Id}"))
                    && !card.Disabled, "A spent unit retains its native inspectable card across projection updates");
                var corners = card.GetNode<Control>("Content/Portrait/SelectedCorners");
                Require(corners.IsVisibleInTree() && corners.MouseFilter == Control.MouseFilterEnum.Ignore,
                    "A selected spent portrait keeps its focus cue without intercepting clicks.");
                var health = card.GetNode<ProgressBar>("Content/Health");
                Require(health.Value == members[0].Health.Value && card.GetNode<Label>("Content/Portrait/ActionState/Mark").Text == "✓",
                    "The retained card projects current HP and spent state");
                emitted = null;
                card.GrabFocus();
                SendEnter();
                await Frames();
                Require(emitted is { Kind: TacticalHudIntentKind.FocusUnit } && emitted.Unit == first.Id && emitted.Stamp == rows.Stamp,
                    "Spent roster selection emits only revision-bound inspection focus");
                Control? terrainContext = null;
                foreach (var cell in new[] { new BoardCell(13, 9), new BoardCell(7, 13), new BoardCell(12, 6) })
                {
                    var hovered = c01.ProjectHud(rows.Stamp, new(), TacticalHit.Ground(cell), null, false);
                    hud.Apply(hovered);
                    await Frames();
                    var panel = hud.GetNode<PanelContainer>("TerrainContext");
                    var tile = hovered.Sections.Single(section => section.Key == "tile");
                    string Fact(string key) => tile.Rows.Single(row => row.Key == key).Label;
                    var name = hovered.Sections.FirstOrDefault(section => section.Key == "site")?.Title ?? tile.Title;
                    var coordinate = panel.GetNode<Label>("Content/Heading/Coordinate");
                    Require(coordinate.GetLineCount() == 1 && coordinate.GetVisibleLineCount() == 1
                        && coordinate.Size.X + .01f >= coordinate.GetCombinedMinimumSize().X,
                        "A coordinate must remain one complete horizontal label, not a narrow wrapped column.");
                    Require(panel.GetNode<Label>("Content/Heading/TerrainName").Text == name
                        && panel.GetNode<Label>("Content/Heading/Coordinate").Text == Fact("coordinate")
                        && panel.GetNode<Label>("Content/Facts").Text == string.Join("  ·  ", Fact("elevation"), Fact("defense"), Fact("cover")),
                        "Terrain context projects the current canonical facts, including named sites, without rebuilding rules.");
                    Require((terrainContext is null || ReferenceEquals(terrainContext, panel))
                        && !panel.GetGlobalRect().Intersects(hud.GetNode<Control>("crownPlate").GetGlobalRect())
                        && !panel.GetGlobalRect().Intersects(hud.GetNode<Control>("PartyStrip").GetGlobalRect())
                        && Walk(panel).OfType<Control>().All(control => control.MouseFilter == Control.MouseFilterEnum.Ignore),
                        "The same contextual readout updates across ground hover without blocking player input or crowding persistent HUD.");
                    terrainContext = panel;
                    CheckBounds(hud, size);
                }
                hud.Apply(rows);
                await Frames();
                Require(hud.GetNodeOrNull<Control>("TerrainContext") is null, "No stale terrain context remains when the cursor leaves the board.");
                hud.ConfigurePresentation(TacticalHudPresentation.Default);
                hud.Apply(rows);
                await Frames();
                var restoredObjectives = (VBoxContainer)hud.FindChild("objectives", true, false);
                Require(restoredObjectives.GetChildren().OfType<Button>().Single().ButtonPressed,
                    "Rebinding the same view to the default profile restores objective expansion");
                RemoveChild(hud);
                hud.Free();
            }
            // Mount the real screen, not a detached label: receipts must respect both the
            // party strip and the separate artwork notice while keeping the map interactive.
            GetWindow().Size = new Vector2I(1920, 1080);
            var screen = new BattleScreen();
            AddChild(screen);
            var rendering = BoardSceneRendering.Load(c01Scene, opening, c01.Snapshot()["map"]!.AsObject());
            screen.BindSession(new(text, presentation.Battle, PortraitCatalogResources.Load(), c01,
                new(AssetCatalog.Load(actorArtPath: c01Scene.ActorArtPath), EnvironmentCatalog.Load(),
                    engine.Grids.Get("square4"), engine.Catalog, rendering.Plane)), opening, c01Scene, "第 1 回合 · 灰旗军 开始行动");
            screen.ConfigureGround(rendering.Ground);
            var receipt = (Label)screen.FindChild("BattleEventLog", true, false);
            var notice = (Label)screen.FindChild("ArtworkNotice", true, false);
            var party = (Control)screen.FindChild("PartyStrip", true, false);
            var objectivesPlate = (Control)screen.FindChild("objectivesPlate", true, false);
            await Frames();
            Require(receipt.GetGlobalRect().Position.X > party.GetGlobalRect().End.X
                && receipt.GetGlobalRect().End.X < objectivesPlate.GetGlobalRect().Position.X,
                $"The first event must fit before a resize: party={party.GetGlobalRect()} receipt={receipt.GetGlobalRect()} goals={objectivesPlate.GetGlobalRect()}.");
            screen.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopLeft);
            foreach (var size in new[] { new Vector2(960, 640), new Vector2(1499, 900), new Vector2(1500, 900), new Vector2(1920, 1080), new Vector2(960, 640) })
            {
                screen.Size = size;
                screen.AppendMessage("莱娅的指挥官回合收入：指挥点加一，中央村落状态已经更新。");
                await Frames();
                var rect = receipt.GetGlobalRect();
                Require(!rect.Intersects(party.GetGlobalRect()) && !rect.Intersects(objectivesPlate.GetGlobalRect()) && rect.End.Y <= notice.GetGlobalRect().Position.Y
                    && screen.GetGlobalRect().Encloses(rect) && receipt.GetLineCount() == receipt.GetVisibleLineCount(),
                    "The two-line C01 journal remains readable and outside party and notice bounds, even when resized across the large layout breakpoint.");
                Require(receipt.GetThemeStylebox("normal") is StyleBoxFlat surface && surface.BgColor.A >= .9f
                    && receipt.MouseFilter == Control.MouseFilterEnum.Ignore && receipt.FocusMode == Control.FocusModeEnum.None,
                    "The event's own backing ensures contrast without intercepting battlefield input.");
            }
            RemoveChild(screen);
            screen.Free();
            Require(stateBefore == EcmaJson.Stringify(c01.Snapshot()), "HUD interaction did not advance canonical battle state");
            GD.Print($"C01_HUD_PROFILE_CHECKS_OK {assertions} assertions");
            GetTree().Quit(0);
        }
        catch (Exception error) { GD.PushError(error.ToString()); GetTree().Quit(1); }
    }
    private async Task<TacticalHud> Mount(TacticalHudProjection projection, TacticalHudArt art, TacticalHudPresentation? profile)
    {
        var hud = new TacticalHud { Theme = TacticalHudStyle.Create() };
        hud.ConfigureArt(art);
        if (profile is not null)
            hud.ConfigurePresentation(profile);
        AddChild(hud);
        hud.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        hud.Apply(projection);
        await Frames();
        return hud;
    }
    private async Task Frames()
    {
        for (var i = 0; i < 6; i++)
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }
    private void SendEnter()
    {
        foreach (var pressed in new[] { true, false })
        {
            using var input = new InputEventKey { Keycode = Key.Enter, PhysicalKeycode = Key.Enter, Pressed = pressed };
            GetViewport().PushInput(input, true);
        }
    }
    private void CheckBounds(TacticalHud hud, Vector2I size)
    {
        foreach (var label in hud.FindChildren("*", "Label", true, false).OfType<Label>().Where(l => l.IsVisibleInTree()))
            Require(new Rect2(Vector2.Zero, size).Encloses(label.GetGlobalRect()) && label.GetLineCount() == label.GetVisibleLineCount(), "C01 label must not clip or leave viewport");
        foreach (var button in hud.FindChildren("*", "Button", true, false).OfType<Button>().Where(b => b.IsVisibleInTree()))
            Require(new Rect2(Vector2.Zero, size).Encloses(button.GetGlobalRect()) && button.Size.X + .01f >= button.GetCombinedMinimumSize().X, "C01 button must remain reachable");
    }
    private static string Snapshot(Node root) => string.Join("\n", Walk(root).OfType<Control>().Select(c => $"{c.GetClass()}|{c.GetGlobalRect()}|{c.Visible}|{c.MouseFilter}|{(c is Label l ? l.Text : c is Button b ? b.Text : "")}|{c.GetThemeFontSize("font_size")}|{c.GetThemeColor("font_color")}|{(c is TextureRect t ? t.Texture?.ResourcePath : "")}"));
    private static IEnumerable<Node> Walk(Node root)
    {
        yield return root;
        foreach (var child in root.GetChildren())
            foreach (var node in Walk(child))
                yield return node;
    }
}
