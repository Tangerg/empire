using System;
using System.Collections.Generic;
using Godot;
using Empire.Presentation.Tactical;

namespace Empire.Presentation;

/// <summary>Renders supplied staging facts; the caller exclusively owns start/reentry and campaign state.</summary>
public partial class CampaignStagingScreen : Control
{
    private readonly List<string> diagnostics = new();
    private int generation;
    private bool submitted;
    private Callable? pendingBattleEntry;
    private CampaignShell? shell;
    private BoxContainer? hero;
    private BoxContainer? panels;
    private BoxContainer? footer;
    private TextureRect? briefingPicture;
    private VBoxContainer? briefingText;
    public override void _Ready() => Resized += ResizeLayout;
    private void ResizeLayout()
    {
        var narrow = Size.X <= 760;
        foreach (var box in new[] { hero, panels, footer })
            if (IsInstanceValid(box))
                box!.Vertical = narrow;
        if (IsInstanceValid(briefingPicture))
            briefingPicture!.CustomMinimumSize = new Vector2(narrow ? 0 : 240, narrow ? 100 : 150);
        if (IsInstanceValid(hero) && IsInstanceValid(briefingText))
            hero!.MoveChild(briefingText!, narrow || !IsInstanceValid(briefingPicture) ? 0 : 1);
    }
    public CampaignStagingView? Presented
    {
        get; private set;
    }
    public IReadOnlyList<string> RenderingDiagnostics => diagnostics.Concat(shell?.RenderingDiagnostics ?? Array.Empty<string>()).ToArray();

    public override void _ExitTree()
    {
        CancelBattleEntryFrame();
        generation++;
        submitted = true;
    }

    public void ShowStaging(CampaignStagingView view, TacticalHudArt unitArt, Action startBattle, Action exitCampaign)
    {
        ArgumentNullException.ThrowIfNull(view);
        ArgumentNullException.ThrowIfNull(unitArt);
        Theme = CampaignUiStyle.Create();
        ArgumentNullException.ThrowIfNull(startBattle);
        ArgumentNullException.ThrowIfNull(exitCampaign);
        CancelBattleEntryFrame();
        generation++;
        var currentGeneration = generation;
        submitted = false;
        Presented = view;
        var crossing = view.LevelId == "c01-01";
        diagnostics.Clear();
        foreach (var child in GetChildren())
        {
            RemoveChild(child);
            child.QueueFree();
        }
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        shell = new CampaignShell();
        AddChild(shell);
        Button? startButton = null;
        shell.Show(new CampaignShellView(view.CampaignTitle, view.ChapterHeading, view.CompletedBattles, view.BattleTotal,
            view.ChapterArt, view.ExitLabel, view.ProgressLabel, view.ArtworkFailureLabel, view.ReadingHint), () =>
            {
                if (submitted || currentGeneration != generation || !IsInsideTree())
                    return;
                submitted = true;
                shell.DisableNavigation();
                if (startButton is not null)
                    startButton.Disabled = true;
                exitCampaign();
            }, lightChrome: crossing);
        var card = crossing ? new PanelContainer() : new DispatchPanel { FieldStage = shell.FieldStage };
        card.Name = "StagingCard";
        card.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        if (crossing) card.AddThemeStyleboxOverride("panel", TacticalHudStyle.FieldVeil("#10191fbc", 16));
        shell.Body.AddChild(card);
        var body = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        body.AddThemeConstantOverride("separation", shell.FieldStage ? 10 : 18);
        card.AddChild(body);
        var column = body;
        briefingPicture = null;
        hero = new BoxContainer { Name = "StagingHero" };
        hero.AddThemeConstantOverride("separation", 24);
        body.AddChild(hero);
        if (view.BriefingArt is { } briefing && Texture(briefing, "briefing scene") is { } scene)
        {
            var picture = briefingPicture = Picture(scene);
            picture.CustomMinimumSize = new Vector2(240, 150);
            picture.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            hero.AddChild(picture);
        }
        briefingText = new VBoxContainer { Name = "StagingBrief", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        briefingText.AddThemeConstantOverride("separation", shell.FieldStage ? 4 : 10);
        hero.AddChild(briefingText);
        briefingText.AddChild(Text(view.Eyebrow, 16, "#d5bc7f"));
        briefingText.AddChild(Text(view.Title, shell.FieldStage ? 25 : 32, "#f1e4c0"));
        briefingText.AddChild(Text(view.Description, 19, "#d4d9cd"));
        panels = new BoxContainer { Name = "StagingPanels" };
        panels.AddThemeConstantOverride("separation", 40);
        body.AddChild(panels);
        var roster = Panel(panels, view.RosterHeading);
        Container rosterRows = roster;
        if (crossing)
        {
            roster.SizeFlagsStretchRatio = 1.55f;
            var formation = new GridContainer { Name = "StagingRosterReadout", Columns = 3 };
            formation.AddThemeConstantOverride("h_separation", 14);
            formation.AddThemeConstantOverride("v_separation", 8);
            roster.AddChild(formation);
            rosterRows = formation;
        }
        foreach (var unit in view.Roster)
        {
            var row = new HBoxContainer { Name = "Roster_" + unit.Id };
            row.AddThemeConstantOverride("separation", crossing ? 7 : 14);
            if (crossing) row.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            rosterRows.AddChild(row);
            var identity = new TacticalHudPortrait(unit.UnitType, unit.ActorKey, "#ffffff");
            Texture2D? avatar = unit.Portrait is { } portrait ? Texture(portrait, $"portrait {unit.Id}") : null;
            if (avatar is not null && !shell.FieldStage)
                avatar = unitArt.FramePortraitArtwork(identity, avatar);
            if (avatar is null)
            {
                try
                {
                    avatar = unitArt.Portrait(new TacticalHudPortrait(unit.UnitType, unit.ActorKey, "#ffffff"));
                }
                catch (MissingArtResourceException error) { diagnostics.Add($"Roster {unit.Id}: {error.Message}"); }
            }
            if (avatar is not null)
            {
                var picture = CharacterPortrait.Create(avatar);
                if (shell.FieldStage)
                    picture.TextureFilter = shell.Presented?.Art.Cast == "twin-hills"
                        ? TextureFilterEnum.LinearWithMipmaps : TextureFilterEnum.Nearest;
                picture.Name = "Avatar";
                picture.CustomMinimumSize = Vector2.One * (crossing ? 44 : 56);
                row.AddChild(picture);
            }
            var labels = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            row.AddChild(labels);
            labels.AddChild(Text(unit.Name, crossing ? 18 : 20, "#eee5cf"));
            var statusText = Text(unit.Status, crossing ? 14 : 15,
                crossing ? unit.OpeningHealth is < 1 ? "#ffd0a7" : "#c6d0c9" : "#bbc8b9");
            statusText.Name = "OpeningStatus";
            if (crossing) statusText.AutowrapMode = TextServer.AutowrapMode.Off;
            labels.AddChild(statusText);
        }
        var status = Panel(panels, view.StateHeading);
        if (crossing) status.SizeFlagsStretchRatio = .70f;
        if (view.Resources.Count == 0)
            status.AddChild(Text(view.EmptyResources, 18, "#bbc8b9"));
        foreach (var resource in view.Resources)
            status.AddChild(ValueRow(resource.Label, resource.Amount));
        status.AddChild(new HSeparator());
        if (view.Relations.Count == 0)
            status.AddChild(Text(view.EmptyRelations, 18, "#bbc8b9"));
        foreach (var relation in view.Relations)
        {
            status.AddChild(ValueRow(relation.Label, relation.Amount));
            status.AddChild(new ProgressBar { Value = relation.Fill * 100, ShowPercentage = false, CustomMinimumSize = new Vector2(0, 8) });
        }
        footer = new BoxContainer { Name = "StagingActionRow" };
        footer.AddThemeConstantOverride("separation", 24);
        var footerSurface = new PanelContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        footerSurface.AddThemeStyleboxOverride("panel", crossing ? TacticalHudStyle.FieldVeil("#11191f9e", 7)
            : shell.FieldStage ? CampaignUiStyle.FieldFrame(9)
            : TacticalHudStyle.Panel("#30291f", 16));
        shell.Footer.AddChild(footerSurface);
        footerSurface.AddChild(footer);
        footer.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        footer.AddThemeConstantOverride("separation", 18);
        footer.AddChild(Text(view.ActionNote, 16, "#b8c6b6"));
        var button = new Button { Name = "StartBattle", Text = view.StartLabel, CustomMinimumSize = new Vector2(210, 48) };
        if (crossing) TacticalHudStyle.FieldVeilButton(button, 10, prominent: true);
        else if (shell.FieldStage) CampaignUiStyle.FieldAction(button, primary: true);
        startButton = button;
        CampaignButtonActivation.Connect(this, button, () => !submitted && currentGeneration == generation, () =>
        {
            submitted = true;
            button.Disabled = true;
            shell.DisableNavigation();
            if (!crossing || DisplayServer.GetName() == "headless")
            {
                startBattle();
                return;
            }
            button.Text = view.EnteringBattleLabel;
            button.AddThemeColorOverride("font_disabled_color", TacticalHudStyle.Ink);
            // Let the accepted state reach the viewport before synchronous
            // preparation can replace this screen. No timed delay: submit as
            // soon as this real frame was drawn, outside the render callback.
            var rendered = Callable.From(() =>
            {
                pendingBattleEntry = null;
                Callable.From(() =>
                {
                    if (IsInsideTree() && currentGeneration == generation && submitted)
                        startBattle();
                }).CallDeferred();
            });
            pendingBattleEntry = rendered;
            RenderingServer.Singleton.Connect(RenderingServer.SignalName.FramePostDraw, rendered, (uint)ConnectFlags.OneShot);
        });
        footer.AddChild(button);
        CampaignUiStyle.InitialFocus(button);
        ResizeLayout();
        if (diagnostics.Count > 0 && shell.RenderingDiagnostics.Count == 0)
            column.AddChild(Text(view.ArtworkFailureLabel, 16, "#efb76c"));
    }

    private void CancelBattleEntryFrame()
    {
        if (pendingBattleEntry is not { } rendered)
            return;
        RenderingServer.Singleton.Disconnect(RenderingServer.SignalName.FramePostDraw, rendered);
        pendingBattleEntry = null;
    }

    private Texture2D? Texture(NarrativeArt art, string purpose)
    {
        if (art.ResourcePath is null)
        {
            diagnostics.Add($"Original {purpose} is not exported: {art.Source}");
            return null;
        }
        if (!ResourceLoader.Exists(art.ResourcePath))
        {
            diagnostics.Add($"Exported {purpose} is missing: {art.ResourcePath} (source {art.Source})");
            return null;
        }
        return GD.Load<Texture2D>(art.ResourcePath) ?? throw new InvalidOperationException($"Cannot load {purpose}: {art.ResourcePath}");
    }
    private static VBoxContainer Panel(Node parent, string heading)
    {
        var panel = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        panel.AddThemeConstantOverride("separation", 12);
        parent.AddChild(panel);
        panel.AddChild(Text(heading, 23, "#e6d5a5"));
        return panel;
    }
    private static HBoxContainer ValueRow(string label, string value)
    {
        var row = new HBoxContainer();
        row.AddChild(Text(label, 18, "#bbc8b9"));
        var amount = Text(value, 19, "#eeddb1");
        amount.AutowrapMode = TextServer.AutowrapMode.Off;
        amount.SizeFlagsHorizontal = SizeFlags.ShrinkEnd;
        amount.HorizontalAlignment = HorizontalAlignment.Right;
        row.AddChild(amount);
        return row;
    }
    private static TextureRect Picture(Texture2D texture) => new()
    {
        Texture = texture,
        ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
        StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered,
        MouseFilter = MouseFilterEnum.Ignore
    };
    private static Label Text(string value, int size, string color)
    {
        var label = new Label { Text = value, AutowrapMode = TextServer.AutowrapMode.WordSmart, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        label.AddThemeFontSizeOverride("font_size", size);
        label.AddThemeColorOverride("font_color", new Color(color));
        return label;
    }
}
