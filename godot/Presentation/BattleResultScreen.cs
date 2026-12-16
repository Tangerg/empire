#nullable enable
using System;
using Godot;
using Empire.Presentation.Feedback;
using Empire.Presentation.Tactical;
using Empire.Localization;

namespace Empire.Presentation;

/// <summary>Result facts and one explicit navigation action; no campaign decisions live here.</summary>
public partial class BattleResultScreen : Control
{
    private int generation;
    private bool handled;
    private bool fieldArt;
    private bool lightChrome;
    private BoxContainer actions = null!;
    private CampaignShell? shell;
    private ConfirmationDialog? campConfirmation;
    private ReadingScroll? readingScroll;
    public System.Collections.Generic.IReadOnlyList<string> RenderingDiagnostics => shell?.RenderingDiagnostics ?? Array.Empty<string>();
    public override void _ExitTree()
    {
        generation++;
        handled = true;
    }

    public void ShowCompletion(GameText text, string heading, string reason, bool victory, Action settle, Action retry, Action exit,
        System.Collections.Generic.IReadOnlyList<string>? journal = null, bool field = false, Texture2D? completionFrame = null)
    {
        fieldArt = field;
        var column = Begin(readingHint: text.Format("ui.campaign.reading_hint"), completionFrame: completionFrame);
        Line(column, heading, 36);
        Line(column, reason);
        AddJournal(column, journal, text.Format("ui.battle.log"));
        if (victory)
            ActionButton(actions, "Settle", text.Format("ui.result.settle"), settle, primary: true);
        ActionButton(actions, "Retry", text.Format("ui.result.retry"), retry, primary: !victory);
        Button exitButton = null!;
        exitButton = ActionButton(actions, "Exit", text.Format("ui.result.camp"), exit,
            commit => RequestCampExit(text, commit, exitButton));
    }

    private void AddJournal(VBoxContainer column, System.Collections.Generic.IReadOnlyList<string>? journal, string journalTitle)
    {
        if (journal is not { Count: > 0 })
            return;
        var token = generation;
        var scroll = readingScroll ?? throw new InvalidOperationException("Completion reading surface is absent.");
        var button = new Button { Name = "CompletionBattleLog", Text = "+ " + journalTitle, CustomMinimumSize = new Vector2(0, 42) };
        var body = new RichTextLabel
        {
            Name = "CompletionBattleLogText",
            Text = string.Join("\n\n", journal),
            Visible = false,
            BbcodeEnabled = false,
            FitContent = true,
            ScrollActive = false,
            SelectionEnabled = true,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            FocusMode = FocusModeEnum.None
        };
        if (lightChrome) TacticalHudStyle.FieldVeilButton(button, 8);
        else if (fieldArt) CampaignUiStyle.FieldAction(button);
        column.AddChild(button);
        column.AddChild(body);
        CampaignButtonActivation.Connect(this, button,
            () => !handled && token == generation && IsInsideTree() && campConfirmation is null,
            () =>
            {
                body.Visible = !body.Visible;
                button.Text = (body.Visible ? "− " : "+ ") + journalTitle;
                if (body.Visible)
                    scroll.GrabFocus();
                else
                {
                    scroll.ScrollVertical = 0;
                    button.GrabFocus();
                }
            });
    }

    private void RequestCampExit(GameText text, Action commit, Button button)
    {
        var token = generation;
        var dialog = new ConfirmationDialog
        {
            Name = "CampConfirmation",
            Title = text.Format("ui.battle.camp_title"),
            DialogText = text.Format("ui.battle.camp_warning"),
            CancelButtonText = text.Format("ui.common.cancel")
        };
        CampaignUiStyle.ConfigureDialog(dialog, text.Format("ui.battle.camp_confirm"), fieldArt);
        campConfirmation = dialog;
        CampaignUiStyle.OpenConfirmation(this, dialog,
            () => !handled && token == generation && IsInsideTree() && (campConfirmation is null || ReferenceEquals(campConfirmation, dialog)), commit,
            () =>
            {
                if (ReferenceEquals(campConfirmation, dialog))
                    campConfirmation = null;
            }, button);
    }

    private VBoxContainer Begin(CampaignShellView? shellView = null, Action? onExit = null, string readingHint = "", bool compact = false, Texture2D? completionFrame = null)
    {
        Theme = CampaignUiStyle.Create();
        generation++;
        handled = false;
        AutoTranslateMode = AutoTranslateModeEnum.Disabled;
        foreach (Node child in GetChildren())
        {
            RemoveChild(child);
            child.QueueFree();
        }
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        shell = null;
        readingScroll = null;
        lightChrome = compact || completionFrame is not null;
        if (shellView is not null)
        {
            ArgumentNullException.ThrowIfNull(onExit);
            shell = new CampaignShell();
            AddChild(shell);
            var token = generation;
            shell.Show(shellView with
            {
                ReadingHint = readingHint
            }, () =>
            {
                if (handled || token != generation || !IsInsideTree())
                    return;
                handled = true;
                shell.DisableNavigation();
                onExit();
            }, lightChrome: compact);
            PanelContainer summaryCard = compact
                ? new PanelContainer { Name = "ResultSummary", SizeFlagsHorizontal = SizeFlags.ExpandFill }
                : new DispatchPanel { FieldStage = fieldArt, SizeFlagsHorizontal = SizeFlags.ExpandFill };
            if (compact) summaryCard.AddThemeStyleboxOverride("panel", TacticalHudStyle.FieldVeil("#10191fbf", 22));
            shell.Body.AddChild(summaryCard);
            var content = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            content.AddThemeConstantOverride("separation", 18);
            summaryCard.AddChild(content);
            actions = ActionRail(shell.Footer, compact);
            return content;
        }
        Control background = completionFrame is { } frame
            ? new TextureRect
            {
                Name = "CompletionBattlefield",
                Texture = frame,
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.Scale,
                MouseFilter = MouseFilterEnum.Ignore
            }
            : new ColorRect { Color = new Color("#25291f"), MouseFilter = MouseFilterEnum.Ignore };
        background.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(background);
        var margin = new MarginContainer();
        margin.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        if (completionFrame is not null)
        {
            margin.AnchorLeft = .24f;
            margin.AnchorRight = .76f;
            margin.AnchorTop = .59f;
            margin.AddThemeConstantOverride("margin_bottom", 32);
        }
        else
        {
            foreach (var edge in new[] { "left", "right", "top", "bottom" })
                margin.AddThemeConstantOverride($"margin_{edge}", 48);
        }
        AddChild(margin);
        var layout = new VBoxContainer();
        layout.AddThemeConstantOverride("separation", 16);
        margin.AddChild(layout);
        var scroll = new ReadingScroll
        {
            Name = "ResultScroll",
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            SizeFlagsVertical = SizeFlags.ExpandFill
        };
        readingScroll = scroll;
        layout.AddChild(scroll);
        var column = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        column.AddThemeConstantOverride("separation", 22);
        PanelContainer card = completionFrame is not null
            ? new PanelContainer { Name = "CompletionCard", SizeFlagsHorizontal = SizeFlags.ExpandFill }
            : new DispatchPanel { FieldStage = fieldArt, SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ShrinkCenter };
        if (completionFrame is not null)
            card.AddThemeStyleboxOverride("panel", TacticalHudStyle.FieldVeil("#192933df", 20));
        scroll.AddChild(card);
        card.AddChild(column);
        layout.AddChild(scroll.CreateReadingHint(readingHint));
        actions = ActionRail(layout);
        return column;
    }

    private BoxContainer ActionRail(Node parent, bool compact = false)
    {
        if (compact)
            parent.AddChild(new Control { MouseFilter = MouseFilterEnum.Ignore, SizeFlagsHorizontal = SizeFlags.ExpandFill });
        var surface = new PanelContainer
        {
            Name = "ResultActions",
            SizeFlagsHorizontal = compact ? SizeFlags.ShrinkEnd : SizeFlags.ExpandFill,
            CustomMinimumSize = compact ? new Vector2(280, 0) : Vector2.Zero
        };
        surface.AddThemeStyleboxOverride("panel", compact ? TacticalHudStyle.FieldVeil("#11191f9e", 9)
            : lightChrome ? TacticalHudStyle.FieldVeil("#17232ccd", 10)
            : fieldArt ? CampaignUiStyle.FieldFrame(16) : TacticalHudStyle.Panel("#30291f", 16));
        parent.AddChild(surface);
        var row = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        row.AddThemeConstantOverride("separation", 12);
        surface.AddChild(row);
        return row;
    }

    private static void Line(VBoxContainer column, string text, int size = 20)
    {
        var label = new Label { Text = text, AutowrapMode = TextServer.AutowrapMode.WordSmart, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        label.AddThemeFontSizeOverride("font_size", size);
        label.AddThemeColorOverride("font_color", new Color("#eee1bd"));
        column.AddChild(label);
    }

    private Button ActionButton(BoxContainer column, string name, string text, Action action, Action<Action>? request = null, bool primary = false)
    {
        var token = generation;
        var button = new Button { Name = name, Text = text, SizeFlagsHorizontal = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(0, 48) };
        if (lightChrome) TacticalHudStyle.FieldVeilButton(button, 10, prominent: primary || name == "Proceed");
        else if (fieldArt) CampaignUiStyle.FieldAction(button, name is "Settle" or "Proceed");
        bool Current() => !handled && token == generation && IsInsideTree()
            && GodotObject.IsInstanceValid(button) && button.IsInsideTree() && campConfirmation is null;
        void Commit()
        {
            if (!Current())
                return;
            handled = true;
            foreach (var child in column.GetChildren())
                if (child is Button control)
                    control.Disabled = true;
            action();
        }
        CampaignButtonActivation.Connect(this, button, Current, () =>
        {
            if (!Current())
                return;
            if (request is null)
                Commit();
            else
                request(Commit);
        });
        column.AddChild(button);
        if (name is "Settle" or "Proceed" or "Retry")
            CampaignUiStyle.InitialFocus(button);
        return button;
    }

    internal static CampaignShellView SummaryShell(NarrativeContext context, int chapter, bool twinHills)
    {
        var view = CampaignShellView.Create(context, chapter, twinHills ? "C01-CH01-S01" : null);
        return twinHills ? view.AtAftermath(context) : view;
    }

    public void ShowResult(string outcome, CampaignBattleSummary summary, Action proceed, CampaignShellView? shellView = null, Action? onExit = null,
        CampaignRosterResult? roster = null, bool field = false)
    {
        if (outcome != "victory")
            throw new ArgumentException("Only committed victories have a campaign result summary.", nameof(outcome));
        fieldArt = field;
        var compact = field && shellView?.Art.Lantern is not null;
        var column = Begin(shellView, onExit, summary.ReadingHint, compact);
        if (compact)
        {
            ComposeFieldReport(column, summary, roster);
            ActionButton(actions, "Proceed", summary.ContinueLabel, proceed);
            return;
        }
        void Line(string text, int size = 20) => BattleResultScreen.Line(column, text, size);
        Line(summary.Heading, 24);
        Line(summary.Title, 36);
        Line(summary.Outcome);
        var metrics = new GridContainer { Name = "ResultMetrics", Columns = 2, SizeFlagsHorizontal = SizeFlags.ShrinkBegin };
        metrics.AddThemeConstantOverride("h_separation", 24);
        column.AddChild(metrics);
        void FitMetrics() => metrics.CustomMinimumSize = new Vector2(Math.Min(440, column.Size.X), 0);
        column.Resized += FitMetrics;
        FitMetrics();
        foreach (var metric in summary.Metrics)
        {
            metrics.AddChild(new Label { Text = metric.Label, AutowrapMode = TextServer.AutowrapMode.WordSmart, SizeFlagsHorizontal = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(0, 32) });
            metrics.AddChild(new Label { Text = metric.Value.ToString(System.Globalization.CultureInfo.InvariantCulture), AccessibilityName = metric.Label });
        }
        Line(summary.FallenLabel + "\n" + summary.FallenText);
        Line(summary.SignalsLabel + "\n" + summary.SignalsText);
        if (roster is { Rows.Count: > 0 })
            AddRoster(column, roster);
        ActionButton(actions, "Proceed", summary.ContinueLabel, proceed);
    }

    private static void ComposeFieldReport(VBoxContainer column, CampaignBattleSummary summary, CampaignRosterResult? roster)
    {
        column.AddThemeConstantOverride("separation", 12);
        var heading = new HBoxContainer();
        heading.AddThemeConstantOverride("separation", 18);
        column.AddChild(heading);
        var headingText = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        heading.AddChild(headingText);
        headingText.AddChild(CampaignShell.Text(summary.Heading, 18, "#e8c685", "ResultHeading"));
        headingText.AddChild(CampaignShell.Text(summary.Title, 34, "#f6ead2", "ResultBattleTitle"));
        var metrics = new HBoxContainer { Name = "ResultMetrics", SizeFlagsVertical = SizeFlags.ShrinkCenter };
        metrics.AddThemeConstantOverride("separation", 16);
        heading.AddChild(metrics);
        foreach (var metric in summary.Metrics)
        {
            var cell = new VBoxContainer { CustomMinimumSize = new Vector2(84, 0) };
            metrics.AddChild(cell);
            var value = CampaignShell.Text(metric.Value.ToString(System.Globalization.CultureInfo.InvariantCulture), 29,
                "#f6ead2");
            value.HorizontalAlignment = HorizontalAlignment.Center;
            value.AccessibilityName = metric.Label;
            cell.AddChild(value);
            var label = CampaignShell.Text(metric.Label, 16, "#bbcbd3");
            label.HorizontalAlignment = HorizontalAlignment.Center;
            cell.AddChild(label);
        }
        column.AddChild(CampaignShell.Text(summary.Outcome, 19, "#c5d5db", "ResultOutcome"));

        var sections = new HBoxContainer { Name = "ResultEvidence" };
        sections.AddThemeConstantOverride("separation", 18);
        column.AddChild(sections);
        var evidence = new VBoxContainer();
        sections.AddChild(evidence);
        evidence.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        evidence.AddThemeConstantOverride("separation", 7);
        evidence.AddChild(CampaignShell.Text(summary.SignalsLabel, 19, "#e8c685"));
        foreach (var text in summary.Signals.Count > 0 ? summary.Signals : new[] { summary.SignalsText })
            evidence.AddChild(CampaignShell.Text(text, 18, "#f3e6cc"));
        evidence.AddChild(CampaignShell.Text(summary.FallenLabel + " · " + summary.FallenText, 17, "#bdcad2"));

        if (roster is { Rows.Count: > 0 })
        {
            var people = new VBoxContainer { Name = "SettledRoster" };
            sections.AddChild(people);
            people.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            people.AddThemeConstantOverride("separation", 7);
            people.AddChild(CampaignShell.Text(roster.Heading, 19, "#e8c685"));
            foreach (var unit in roster.Rows)
            {
                var row = new HBoxContainer { Name = "Settled_" + unit.Id };
                row.AddThemeConstantOverride("separation", 12);
                people.AddChild(row);
                var name = CampaignShell.Text(unit.Name, 18, "#f3e6cc");
                name.CustomMinimumSize = new Vector2(96, 0);
                name.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
                row.AddChild(name);
                row.AddChild(CampaignShell.Text(unit.Opening + "  →  " + unit.Settled, 17, "#bdcad2"));
            }
        }
    }

    private static void AddRoster(VBoxContainer column, CampaignRosterResult roster)
    {
        var panel = new VBoxContainer { Name = "SettledRoster", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        panel.AddThemeConstantOverride("separation", 12);
        column.AddChild(panel);
        panel.AddChild(new HSeparator());
        Line(panel, roster.Heading, 24);
        foreach (var unit in roster.Rows)
        {
            var row = new VBoxContainer { Name = "Settled_" + unit.Id };
            row.AddThemeConstantOverride("separation", 4);
            panel.AddChild(row);
            Line(row, unit.Name, 20);
            Line(row, unit.Opening + "  →  " + unit.Settled, 17);
        }
    }
}
