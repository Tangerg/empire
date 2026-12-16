#nullable enable
using System;
using Godot;
using Empire.Presentation.Feedback;
using Empire.Localization;

namespace Empire.Presentation;

/// <summary>Result facts and one explicit navigation action; no campaign decisions live here.</summary>
public partial class BattleResultScreen : Control
{
    private int generation;
    private bool handled;
    private bool fieldArt;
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
        System.Collections.Generic.IReadOnlyList<string>? journal = null, bool field = false)
    {
        fieldArt = field;
        var column = Begin(readingHint: text.Format("ui.campaign.reading_hint"));
        Line(column, heading, 36);
        Line(column, reason);
        AddJournal(column, journal, text.Format("ui.battle.log"));
        if (victory)
            ActionButton(actions, "Settle", text.Format("ui.result.settle"), settle);
        ActionButton(actions, "Retry", text.Format("ui.result.retry"), retry);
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
        if (fieldArt) CampaignUiStyle.FieldAction(button);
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

    private VBoxContainer Begin(CampaignShellView? shellView = null, Action? onExit = null, string readingHint = "")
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
            });
            var summaryCard = new DispatchPanel { FieldStage = fieldArt, SizeFlagsHorizontal = SizeFlags.ExpandFill };
            shell.Body.AddChild(summaryCard);
            var content = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            content.AddThemeConstantOverride("separation", 18);
            summaryCard.AddChild(content);
            actions = ActionRail(shell.Footer);
            return content;
        }
        var background = new ColorRect { Color = new Color("#25291f"), MouseFilter = MouseFilterEnum.Ignore };
        background.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(background);
        var margin = new MarginContainer();
        margin.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        foreach (var edge in new[] { "left", "right", "top", "bottom" })
            margin.AddThemeConstantOverride($"margin_{edge}", 48);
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
        var card = new DispatchPanel { FieldStage = fieldArt, SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ShrinkCenter };
        scroll.AddChild(card);
        card.AddChild(column);
        layout.AddChild(scroll.CreateReadingHint(readingHint));
        actions = ActionRail(layout);
        return column;
    }

    private BoxContainer ActionRail(Node parent)
    {
        var surface = new PanelContainer { Name = "ResultActions", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        surface.AddThemeStyleboxOverride("panel", fieldArt ? CampaignUiStyle.FieldFrame(16) : Empire.Presentation.Tactical.TacticalHudStyle.Panel("#30291f", 16));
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

    private Button ActionButton(BoxContainer column, string name, string text, Action action, Action<Action>? request = null)
    {
        var token = generation;
        var button = new Button { Name = name, Text = text, SizeFlagsHorizontal = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(0, 48) };
        if (fieldArt) CampaignUiStyle.FieldAction(button, name is "Settle" or "Proceed");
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
        return twinHills
            ? view with { Dusk = true, LanternLit = context.LastBattleSignals?.Contains("ferry_answered") == true }
            : view;
    }

    public void ShowResult(string outcome, CampaignBattleSummary summary, Action proceed, CampaignShellView? shellView = null, Action? onExit = null,
        CampaignRosterResult? roster = null, bool field = false)
    {
        if (outcome != "victory")
            throw new ArgumentException("Only committed victories have a campaign result summary.", nameof(outcome));
        fieldArt = field;
        var column = Begin(shellView, onExit, summary.ReadingHint);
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
            metrics.AddChild(new Label { Text = metric.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) });
        }
        Line(summary.FallenLabel + "\n" + summary.FallenText);
        Line(summary.SignalsLabel + "\n" + summary.SignalsText);
        if (roster is { Rows.Count: > 0 })
            AddRoster(column, roster);
        ActionButton(actions, "Proceed", summary.ContinueLabel, proceed);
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
