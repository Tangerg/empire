#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Text.Json.Nodes;
using Empire.Application;
using Empire.Localization;
using Empire.Core;
using Empire.Core.Determinism;
using Empire.Core.Engine;
using Empire.Core.Lifecycle;
using Empire.Presentation.Feedback;
using Godot;

namespace Empire.Presentation;

/// <summary>Native navigation and save regressions. Generated save fixtures require isolated temporary user data.</summary>
public partial class BattleResultFlowChecks : Node
{
    private int assertions;
    private readonly List<string> failures = new();
    private GameText messages = null!;
    private CampaignBattleSummary Summary = null!;

    public override async void _Ready()
    {
        try
        {
            var userData = RequireIsolatedUserData();
            Require(!System.IO.Directory.Exists(userData) || System.IO.Directory.EnumerateFileSystemEntries(userData)
                .All(entry => System.IO.Path.GetFileName(entry) == "logs"),
                "Result-flow checks refuse pre-existing user data before mounting any game; use a fresh generated directory.");
            messages = GodotTextCatalog.LoadSimplifiedChinese();
            Summary = new CampaignBattleSummary(messages, "Fixture battle", 1, "Fixture victory", 4, 3, 0,
                new[] { "Fixture ally" }, new[] { "Fixture battlefield record" }, 7);
        }
        catch (Exception error) { GD.PushError("Result-flow safety guard: " + error); GetTree().Quit(1); return; }
        await Check("isolated clean prebattle autosave", CheckPrebattleAutosave);
        await Check("completion one-shot navigation", CheckCompletionButtons);
        await Check("completion readonly journal", CheckCompletionJournal);
        await Check("result summary and invalid outcomes", CheckSummary);
        await Check("stale rebind and unmount callbacks", CheckStaleButtons);
        await Check("confirmation owner lifetime", CheckConfirmationOwnerLifetime);
        Check("historical battle save remains rejected", CheckHistoricalBattleSaveRejected);
        foreach (var outcome in new[] { "victory", "defeat", "draw" })
            foreach (var action in outcome == "victory" ? new[] { "Settle", "Retry", "Exit" } : new[] { "Retry", "Exit" })
                await Check($"game {outcome}/{action}", () => CheckGameFlow(outcome, action));
        try
        {
            await CheckBusySaveLoad();
        }
        catch (Exception error) { failures.Add("busy save/load keyboard and direct entry: " + error); }
        if (failures.Count == 0)
        {
            GD.Print($"Battle result-flow native checks passed: {assertions} assertions.");
            GetTree().Quit();
        }
        else
        {
            foreach (var failure in failures)
                GD.PushError(failure);
            GD.Print($"Battle result-flow native checks failed: {failures.Count} groups, {assertions} assertions reached.");
            GetTree().Quit(1);
        }
    }

    private async Task CheckCompletionJournal()
    {
        var screen = new BattleResultScreen();
        AddChild(screen);
        screen.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopLeft);
        screen.Size = new Vector2(960, 640);
        var calls = 0;
        // Layout stress input, not a change to the production BattleLog's 60-entry bound.
        var journal = Enumerable.Range(0, 80).Select(index => $"可见战报 {index:D2}：本条记录只来自战场已过滤的文本快照。伤害与阵亡细节供战后查阅。").ToList();
        journal.Add("最后一条可见记录 [b]不解释标记[/b]");
        screen.ShowCompletion(messages, "胜利", "Fixture reason", true, () => calls++, () => calls++, () => calls++, journal);
        screen.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopLeft);
        screen.Size = new Vector2(960, 640);
        var toggle = Descendants(screen).OfType<Button>().Single(button => button.Name == "CompletionBattleLog");
        var body = Descendants(screen).OfType<RichTextLabel>().Single(label => label.Name == "CompletionBattleLogText");
        var scroll = Descendants(screen).OfType<ReadingScroll>().Single();
        var expected = string.Join("\n\n", journal);
        journal.Clear();
        journal.Add("later mutation must not appear");
        Require(body.Text == expected && !body.Visible && !body.BbcodeEnabled && !body.ScrollActive,
            "Completion journal is a detached, collapsed plain-text snapshot using the existing reading surface.");
        Press(toggle);
        Press(toggle);
        await Layout();
        Require(body.Visible && calls == 0 && scroll.HasFocus(), "Repeated queued journal activation expands once and focuses keyboard reading without navigating.");
        await Layout();
        scroll._GuiInput(new InputEventKey { Keycode = Key.End, Pressed = true });
        await Layout();
        var bar = scroll.GetVScrollBar();
        Require(bar.MaxValue > bar.Page && Math.Abs(scroll.ScrollVertical - (bar.MaxValue - bar.Page)) <= 1,
            "End reaches the final journal entry in the existing ReadingScroll at 960x640.");
        var footer = Descendants(screen).OfType<PanelContainer>().Single(panel => panel.Name == "ResultActions");
        Require(footer.GetGlobalRect().End.Y <= screen.GetGlobalRect().End.Y + 1,
            "A long completion journal never pushes navigation below the result viewport.");
        Press(toggle);
        await Layout();
        Require(!body.Visible && scroll.ScrollVertical == 0 && calls == 0, "Collapsing restores compact completion without navigating.");
        Press(CompletionButtons(screen).Single(button => button.Name == "Exit"));
        await Layout();
        var confirmation = CampConfirmation(screen);
        Press(toggle);
        await Layout();
        Require(!body.Visible && calls == 0 && confirmation.Visible, "Journal cannot bypass or steal focus from pending Camp confirmation.");
        Press(confirmation.GetCancelButton());
        await Layout();
        Press(toggle);
        await Layout();
        Require(body.Visible && calls == 0, "Canceling Camp restores readonly journal access.");
        Press(toggle);
        screen.ShowCompletion(messages, "New", "New reason", false, () => calls++, () => calls++, () => calls++, []);
        await Layout();
        Require(!Descendants(screen).OfType<Button>().Any(button => button.Name == "CompletionBattleLog") && calls == 0,
            "Empty replacement journal has no entry and an old queued toggle cannot survive rebind.");
        screen.ShowCompletion(messages, "Again", "Reason", true, () => calls++, () => calls++, () => calls++, ["visible"]);
        var detached = Descendants(screen).OfType<Button>().Single(button => button.Name == "CompletionBattleLog");
        var detachedBody = Descendants(screen).OfType<RichTextLabel>().Single();
        Press(detached);
        RemoveChild(screen);
        AddChild(screen);
        await Layout();
        Require(!detachedBody.Visible && calls == 0, "Unmounting invalidates a queued journal toggle even when the screen is reattached.");
        Retire(screen);
    }

    private async Task CheckCompletionButtons()
    {
        foreach (var victory in new[] { true, false })
            foreach (var first in victory ? new[] { "Settle", "Retry", "Exit" } : new[] { "Retry", "Exit" })
            {
                var screen = new BattleResultScreen();
                AddChild(screen);
                var calls = new List<string>();
                screen.ShowCompletion(messages, victory ? "胜利" : "战败", "Fixture reason", victory,
                    () => calls.Add("Settle"), () => calls.Add("Retry"), () => calls.Add("Exit"));
                var buttons = CompletionButtons(screen).ToDictionary(button => button.Name.ToString());
                Require(buttons.Keys.Order().SequenceEqual((victory ? new[] { "Exit", "Retry", "Settle" } : new[] { "Exit", "Retry" }).Order()), "Completion button family differs by outcome.");
                Require(Labels(screen).Contains("Fixture reason"), "Completion reason is missing.");
                Require(screen.FindChild("ResultMetrics", true, false) is null && !buttons.ContainsKey("Proceed"), "Completion eagerly displays the settlement summary.");
                Press(buttons[first]);
                Require(calls.Count == 0, "Completion navigation ran inside native button dispatch.");
                if (first == "Exit")
                {
                    await Layout();
                    var confirmation = CampConfirmation(screen);
                    Require(confirmation.Visible && calls.Count == 0, "Camp request navigates before confirmation.");
                    Require(confirmation.GetCancelButton().HasFocus() && !confirmation.GetOkButton().HasFocus(),
                        "Camp confirmation must initially focus safe Cancel.");
                    foreach (var button in buttons.Values)
                        Press(button);
                    Require(calls.Count == 0, "A sibling completion action bypassed the pending Camp confirmation.");
                    Press(confirmation.GetOkButton());
                    confirmation.EmitSignal(ConfirmationDialog.SignalName.Confirmed);
                    Require(calls.Count == 0, "Camp navigation must wait until native dialog dispatch completes.");
                    await Layout();
                }
                foreach (var button in buttons.Values)
                {
                    Press(button);
                    Press(button);
                }
                await Layout();
                Require(calls.SequenceEqual(new[] { first }), "Completion navigation is not one-shot across sibling buttons.");
                Require(buttons.Values.All(button => button.Disabled), "Every completion button must disable before navigation.");
                Retire(screen);
            }
    }

    private async Task CheckSummary()
    {
        var screen = new BattleResultScreen();
        AddChild(screen);
        var settled = 0;
        var proceeded = 0;
        screen.ShowCompletion(messages, "胜利", "Fixture reason", true, () =>
        {
            settled++;
            screen.ShowResult("victory", Summary, () => proceeded++);
        }, () => throw new Exception("Unexpected retry"), () => throw new Exception("Unexpected exit"));
        var old = CompletionButtons(screen).ToArray();
        Require(!Labels(screen).Contains(Summary.Title), "Summary title appeared before explicit settle.");
        Press(old.Single(button => button.Name == "Settle"));
        foreach (var button in old)
            Press(button);
        Require(settled == 0 && proceeded == 0, "Settlement ran inside native button dispatch.");
        await Layout();
        Require(settled == 1 && Labels(screen).Contains(Summary.Title), "Explicit settle did not show the victory summary.");
        RequireMetrics(screen, Summary);
        Require(Labels(screen).Contains(Summary.FallenLabel + "\n" + Summary.FallenText) &&
            Labels(screen).Contains(Summary.SignalsLabel + "\n" + Summary.SignalsText), "Victory summary facts are missing.");
        Require(settled == 1 && proceeded == 0, "Queued completion button navigated after summary rebind.");
        var proceed = Buttons(screen).Single();
        Require(proceed.Name == "Proceed", "Summary exposes non-proceed navigation.");
        Press(proceed);
        Press(proceed);
        Require(proceeded == 0, "Summary navigation ran inside native button dispatch.");
        await Layout();
        Require(proceeded == 1 && proceed.Disabled, "Summary proceed is not one-shot.");
        foreach (var invalid in new[] { "defeat", "draw", "", "VICTORY" })
        {
            var before = Labels(screen).ToArray();
            var refused = false;
            try
            {
                screen.ShowResult(invalid, Summary, () => proceeded++);
            }
            catch (ArgumentException) { refused = true; }
            Require(refused && Labels(screen).SequenceEqual(before), "Non-victory summary must reject without rebinding the current view.");
        }
        var alternate = new GameText(key => "Alternate: " + messages.Format(key), System.Globalization.CultureInfo.InvariantCulture);
        screen.ShowCompletion(alternate, "Heading", "Reason", true, () => { }, () => { }, () => { });
        var translated = CompletionButtons(screen).ToDictionary(button => button.Name.ToString(), button => button.Text);
        Require(translated["Settle"] == alternate.Format("ui.result.settle") &&
            translated["Retry"] == alternate.Format("ui.result.retry") && translated["Exit"] == alternate.Format("ui.result.camp"),
            "Completion buttons ignored the injected wording catalog.");
        Press(CompletionButtons(screen).Single(button => button.Name == "Exit"));
        await Layout();
        var confirmation = CampConfirmation(screen);
        Require(confirmation.Title == alternate.Format("ui.battle.camp_title") &&
            confirmation.DialogText == alternate.Format("ui.battle.camp_warning") &&
            confirmation.GetOkButton().Text == alternate.Format("ui.battle.camp_confirm"),
            "Completion Camp confirmation ignored the injected wording catalog.");
        var alternateSummary = new CampaignBattleSummary(alternate, Summary.Title, Summary.Chapter, Summary.Outcome,
            Summary.Turns, Summary.AlliesRemaining, Summary.EnemiesRemaining, Summary.Fallen, Summary.Signals, Summary.StrikeCount);
        screen.ShowResult("victory", alternateSummary, () => { });
        Require(Labels(screen).Contains(alternateSummary.Heading) &&
            Buttons(screen).Single().Text == alternateSummary.ContinueLabel &&
            alternateSummary.Metrics.Select(metric => metric.Value).SequenceEqual(Summary.Metrics.Select(metric => metric.Value)),
            "Result labels did not change independently of the canonical result facts.");
        Retire(screen);
    }

    private async Task CheckConfirmationOwnerLifetime()
    {
        foreach (var hideBeforeConfirmation in new[] { true, false })
        {
            var parent = new Control();
            var owner = new Control();
            parent.AddChild(owner);
            AddChild(parent);
            var calls = 0;
            var dismissed = 0;
            var dialog = new ConfirmationDialog();
            CampaignUiStyle.OpenConfirmation(owner, dialog, () => true, () => calls++, () => dismissed++);
            await Layout();
            if (hideBeforeConfirmation)
                parent.Hide();
            dialog.EmitSignal(ConfirmationDialog.SignalName.Confirmed);
            parent.Hide();
            await Layout();
            Require(calls == 0, "A hidden confirmation owner committed navigation.");
            parent.Show();
            if (GodotObject.IsInstanceValid(dialog) && !dialog.IsQueuedForDeletion())
                dialog.EmitSignal(ConfirmationDialog.SignalName.Canceled);
            await Layout();
            Require(dismissed == 1, "Interrupted confirmation did not release its modal state exactly once.");
            var fresh = new ConfirmationDialog();
            CampaignUiStyle.OpenConfirmation(owner, fresh, () => true, () => calls++, () => dismissed++);
            await Layout();
            fresh.EmitSignal(ConfirmationDialog.SignalName.Confirmed);
            await Layout();
            Require(calls == 1 && dismissed == 2, "A restored confirmation owner cannot accept a fresh action.");
            Retire(parent);
        }
        var retiringOwner = new Control();
        AddChild(retiringOwner);
        var retiringCalls = 0;
        var retiringDialog = new ConfirmationDialog();
        CampaignUiStyle.OpenConfirmation(retiringOwner, retiringDialog, () => true, () => retiringCalls++, () => { });
        await Layout();
        retiringDialog.EmitSignal(ConfirmationDialog.SignalName.Confirmed);
        retiringOwner.QueueFree();
        await Layout();
        Require(retiringCalls == 0, "A confirmation owner queued for deletion committed navigation.");
    }

    private async Task CheckStaleButtons()
    {
        var screen = new BattleResultScreen();
        AddChild(screen);
        var oldCalls = 0;
        var newCalls = 0;
        void BindOld() => screen.ShowCompletion(messages, "Old", "Old reason", true,
            () => oldCalls++, () => oldCalls++, () => oldCalls++);
        BindOld();
        var old = CompletionButtons(screen).ToArray();
        Press(old.Single(button => button.Name == "Exit"));
        await Layout();
        var oldConfirmation = CampConfirmation(screen);
        Require(oldConfirmation.Visible, "Stale-confirmation fixture did not open Camp.");
        screen.ShowCompletion(messages, "New", "New reason", false, () => newCalls++, () => newCalls++, () => newCalls++);
        oldConfirmation.EmitSignal(ConfirmationDialog.SignalName.Confirmed);
        foreach (var button in old)
            Press(button);
        await Layout();
        Require(oldCalls == 0 && newCalls == 0, "Old callback survived a completion rebind.");
        Press(CompletionButtons(screen).Single(button => button.Name == "Retry"));
        await Layout();
        Require(newCalls == 1, "New binding did not get its own one-shot action.");

        BindOld();
        foreach (var button in CompletionButtons(screen))
            Press(button);
        screen.ShowCompletion(messages, "Replacement", "Replacement reason", false,
            () => newCalls++, () => newCalls++, () => newCalls++);
        await Layout();
        Require(oldCalls == 0 && newCalls == 1
            && !Descendants(screen).OfType<ConfirmationDialog>().Any(dialog => dialog.Visible),
            "Queued completion action survived a rebind.");

        BindOld();
        var removed = CompletionButtons(screen).Single(button => button.Name == "Exit");
        var originalParent = removed.GetParent();
        Press(removed);
        originalParent.RemoveChild(removed);
        Press(removed);
        await Layout();
        Require(oldCalls == 0 && !Descendants(screen).OfType<ConfirmationDialog>().Any(dialog => dialog.Visible),
            "An individually removed button opened Camp or navigated while the screen remained mounted.");
        removed.QueueFree();

        BindOld();
        old = CompletionButtons(screen).ToArray();
        Press(old.Single(button => button.Name == "Exit"));
        await Layout();
        oldConfirmation = CampConfirmation(screen);
        RemoveChild(screen);
        oldConfirmation.EmitSignal(ConfirmationDialog.SignalName.Confirmed);
        foreach (var button in old)
            Press(button);
        Require(oldCalls == 0, "Unmounted completion callback navigated.");
        AddChild(screen);
        oldConfirmation.EmitSignal(ConfirmationDialog.SignalName.Confirmed);
        foreach (var button in old)
            Press(button);
        await Layout();
        Require(oldCalls == 0, "Reattachment revived a pre-unmount completion binding.");
        BindOld();
        Press(CompletionButtons(screen).Single(button => button.Name == "Exit"));
        await Layout();
        Press(CampConfirmation(screen).GetOkButton());
        Require(oldCalls == 0, "Rebound Camp action ran inside native confirmation dispatch.");
        await Layout();
        Require(oldCalls == 1, "Explicitly rebound screen did not navigate after remount.");

        BindOld();
        Press(CompletionButtons(screen).Single(button => button.Name == "Exit"));
        await Layout();
        Press(CampConfirmation(screen).GetOkButton());
        screen.ShowCompletion(messages, "Replacement", "Replacement reason", false,
            () => newCalls++, () => newCalls++, () => newCalls++);
        await Layout();
        Require(oldCalls == 1 && newCalls == 1, "A queued Camp confirmation navigated after its completion was rebound.");

        BindOld();
        Press(CompletionButtons(screen).Single(button => button.Name == "Exit"));
        await Layout();
        Press(CampConfirmation(screen).GetOkButton());
        RemoveChild(screen);
        AddChild(screen);
        await Layout();
        Require(oldCalls == 1 && newCalls == 1, "A queued Camp confirmation survived unmount and remount.");

        screen.ShowResult("victory", Summary, () => newCalls++);
        var oldProceed = Buttons(screen).Single();
        Press(oldProceed);
        RemoveChild(screen);
        Press(oldProceed);
        AddChild(screen);
        Press(oldProceed);
        await Layout();
        Require(newCalls == 1, "Unmounted or remounted stale summary callback navigated.");
        screen.ShowResult("victory", Summary, () => newCalls++);
        Press(Buttons(screen).Single());
        await Layout();
        Require(newCalls == 2, "Explicit summary rebind did not restore navigation.");
        Retire(screen);
    }

    private async Task CheckGameFlow(string outcome, string first)
    {
        var game = new GrayFlagGame { ProcessMode = ProcessModeEnum.Disabled };
        AddChild(game);
        var campaign = Field<GrayFlagCampaign>(game, "campaign");
        while (campaign.Node()["type"]!.GetValue<string>() != "battle")
        {
            if (campaign.Node()["type"]!.GetValue<string>() == "choice")
                campaign.Choose(campaign.Choices()[0]!["id"]!.GetValue<string>());
            else
                campaign.Advance();
        }
        campaign.BeginBattle();
        var document = campaign.Save();
        var opening = StateDigest.Hash(campaign.Battle!.Snapshot());
        // All three outcomes are terminal UI fixtures, not native gameplay or route-parity claims.
        var terminal = campaign.Battle!.Snapshot();
        var conclusion = outcome == "draw" ? BattleConclusion.TurnLimitReached()
            : BattleConclusion.LastTeamRemaining(outcome == "victory" ? 1 : 2);
        if (conclusion.Team is { } team)
            foreach (var player in terminal["players"]!.AsArray().OfType<JsonObject>())
                player["alive"] = player["team"]!.GetValue<int>() == team;
        else
        {
            terminal["rules"]!["turnLimit"] = terminal["turn"]!.DeepClone();
            terminal["turn"] = terminal["turn"]!.GetValue<int>() + 1;
        }
        terminal["phase"] = "over";
        terminal["conclusion"] = conclusion.ToJson();
        terminal["scenario"]!["eventCounts"]!["gameOver"] = 1;
        document["battle"] = Field<BattleEngine>(game, "engine").SaveBattle(terminal);
        document["events"] = new JsonArray(new JsonObject { ["type"] = "gameOver", ["conclusion"] = conclusion.ToJson() });
        campaign.Load(document);
        SetField(game, "session", campaign.Battle);
        SetField(game, "screen", null);
        SetField(game, "resultOffered", false);
        var transfersJournal = outcome == "victory" && first == "Settle";
        if (transfersJournal)
        {
            // Terminal state above is explicitly synthetic; this checks production UI handoff, not legal battle progression.
            typeof(GrayFlagGame).GetMethod("ShowBattle", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(game, new object?[] { null });
            var outgoing = Field<BattleScreen>(game, "screen");
            outgoing.AppendMessage("Visible filtered final damage");
            outgoing.AppendMessage("Visible filtered final victory");
        }
        var expectedMetrics = first == "Settle" ? campaign.BattleSummary().Summary : null;
        var pending = StateDigest.Hash(campaign.Snapshot());
        game._Process(0);
        var completion = Field<Control>(game, "view") as BattleResultScreen ?? throw new Exception("Game did not show a completion screen.");
        if (transfersJournal)
        {
            var transferred = Descendants(completion).OfType<RichTextLabel>().Single(label => label.Name == "CompletionBattleLogText");
            Require(transferred.Text.EndsWith("Visible filtered final damage\n\nVisible filtered final victory", StringComparison.Ordinal),
                "Normal completion receives the outgoing BattleScreen's filtered journal before unmounting it.");
            Require(!transferred.Text.Contains("gameOver", StringComparison.Ordinal), "Result journal does not reconstruct raw canonical events.");
        }
        if (conclusion.Kind == "lastTeamRemaining")
            Require(Labels(completion).Contains(messages.Format("battle.result." + outcome))
                && Labels(completion).Contains("仅剩一个阵营未被击败")
                && campaign.BattleSummary().Summary.Outcome == "仅剩一个阵营未被击败",
                "Last-team results retain the perspective-specific heading but describe undefeated teams on both shared surfaces.");
        // Native Esc must reach the terminal UI while the fixture's simulation remains stopped.
        completion.ProcessMode = ProcessModeEnum.Always;
        var buttons = CompletionButtons(completion).ToDictionary(button => button.Name.ToString());
        Require(buttons.ContainsKey("Settle") == (outcome == "victory"), "Game offers settlement for a non-victory or omits victory settlement.");
        Require(!buttons.ContainsKey("Proceed") && completion.FindChild("ResultMetrics", true, false) is null, "Game skips explicit completion and shows summary immediately.");
        Require(campaign.Battle is not null && StateDigest.Hash(campaign.Snapshot()) == pending, "Merely showing completion mutates the campaign.");
        game._Process(1);
        Require(ReferenceEquals(Field<Control>(game, "view"), completion), "Repeated process creates duplicate completion views.");
        var pendingSession = campaign.Battle;
        var pendingSave = StableSave(campaign.Save());
        var savePaths = SavePaths();
        var saveFiles = savePaths.Select(SaveFileState).ToArray();
        void RequirePending(string action)
        {
            Require(ReferenceEquals(Field<GrayFlagCampaign>(game, "campaign"), campaign) &&
                ReferenceEquals(campaign.Battle, pendingSession) && ReferenceEquals(Field<GrayFlagSession>(game, "session"), pendingSession) &&
                ReferenceEquals(Field<Control>(game, "view"), completion) && StableSave(campaign.Save()) == pendingSave,
                $"{action} changed the campaign, terminal session, event history, or completion view.");
            Require(savePaths.Select(SaveFileState).SequenceEqual(saveFiles), $"{action} changed an existing manual or automatic save.");
        }
        foreach (var dismissal in new[] { "Cancel", "Escape", "Close" })
        {
            Press(buttons["Exit"]);
            Press(buttons["Exit"]);
            RequirePending("Requesting Camp");
            await Layout();
            var confirmation = CampConfirmation(completion);
            Require(confirmation.Visible && confirmation.GetCancelButton().HasFocus() && !confirmation.GetOkButton().HasFocus(),
                "Every terminal Camp request must show a confirmation with safe Cancel focused.");
            foreach (var button in buttons.Values)
                Press(button);
            RequirePending("A sibling action during Camp confirmation");
            switch (dismissal)
            {
                case "Cancel":
                    Press(confirmation.GetCancelButton());
                    break;
                case "Escape":
                    GetViewport().PushInput(new InputEventKey { Keycode = Key.Escape, Pressed = true });
                    break;
                case "Close":
                    confirmation.EmitSignal(Window.SignalName.CloseRequested);
                    break;
            }
            Require(!confirmation.Visible && buttons.Values.All(button => !button.Disabled),
                $"{dismissal} did not dismiss Camp confirmation and restore completion actions.");
            confirmation.EmitSignal(ConfirmationDialog.SignalName.Confirmed);
            await Layout();
            Require(!Descendants(completion).OfType<ConfirmationDialog>().Any(dialog => dialog.Visible),
                $"{dismissal} left a visible Camp confirmation after native dispatch.");
            RequirePending($"{dismissal} followed by a late confirmation");
        }
        Press(buttons[first]);
        Press(buttons[first]);
        RequirePending("Completion action before native button dispatch completes");
        if (first == "Exit")
        {
            await Layout();
            var confirmation = CampConfirmation(completion);
            Require(confirmation.Visible && confirmation.GetCancelButton().HasFocus(), "Canceled Camp request could not be reopened.");
            Press(confirmation.GetOkButton());
            confirmation.EmitSignal(ConfirmationDialog.SignalName.Confirmed);
            foreach (var button in buttons.Values)
                Press(button);
            RequirePending("Confirming Camp before native dialog dispatch completes");
            await Layout();
        }
        else
        {
            foreach (var button in buttons.Values)
                Press(button);
            await Layout();
        }
        if (first == "Settle")
        {
            Require(campaign.Battle is null && !campaign.HasPendingBattle, "Explicit settlement did not commit and close the pending battle.");
            var summary = Field<Control>(game, "view") as BattleResultScreen ?? throw new Exception("Settlement did not show the summary screen.");
            Require(!ReferenceEquals(summary, completion), "Settlement did not create a distinct metric summary.");
            RequireMetrics(summary, expectedMetrics!);
            var committedRoster = campaign.Snapshot()["roster"]!.AsObject();
            var roster = summary.FindChild("SettledRoster", true, false)
                ?? throw new InvalidOperationException("Settlement lacks its visible roster.");
            var rosterRows = roster.GetChildren().Where(row => row.Name.ToString().StartsWith("Settled_", StringComparison.Ordinal)).ToArray();
            foreach (var row in rosterRows)
            {
                var id = row.Name.ToString()["Settled_".Length..];
                var unit = EcmaJson.ToElement(committedRoster[id]);
                var status = CampaignRosterText.Status(messages, unit, unit.GetProperty("hpRatio").GetDouble());
                Require(Labels(row).Any(label => label.EndsWith(status, StringComparison.Ordinal)),
                    "Committed roster row reflects actual campaign status.");
            }
            Require(rosterRows.Length == 3,
                "Settlement displays the three bound characters without non-persistent participants.");
            var committed = StateDigest.Hash(campaign.Snapshot());
            await Layout();
            Require(StateDigest.Hash(campaign.Snapshot()) == committed && ReferenceEquals(Field<Control>(game, "view"), summary), "Queued completion navigated or settled twice.");
            var proceed = Buttons(summary).Single(button => button.Name == "Proceed");
            Press(proceed);
            Press(proceed);
            Require(ReferenceEquals(Field<Control>(game, "view"), summary), "Summary navigation ran inside native button dispatch.");
            await Layout();
            Require(!ReferenceEquals(Field<Control>(game, "view"), summary) && StateDigest.Hash(campaign.Snapshot()) == committed,
                "Summary proceed must navigate once without committing the result again.");
        }
        else
        {
            Require(campaign.Battle?.Snapshot()["phase"]?.GetValue<string>() == "playing" &&
                StateDigest.Hash(campaign.Battle.Snapshot()) == opening && StateDigest.Hash(campaign.Snapshot()) == pending,
                "Retry/exit must restore the opening without completing the campaign battle.");
            Require(campaign.AtCamp == (first == "Exit"), "Retry/exit camp state differs.");
            Require(first == "Exit" ? Field<Control>(game, "view") is CampaignStagingScreen : Field<Control>(game, "view") is BattleScreen,
                "Retry/exit navigated to the wrong screen.");
            var next = Field<Control>(game, "view");
            var battle = campaign.Battle;
            await Layout();
            Require(ReferenceEquals(Field<Control>(game, "view"), next) && ReferenceEquals(campaign.Battle, battle), "A stale completion button restarted or exited the replacement battle.");
            Require(savePaths.Select(SaveFileState).SequenceEqual(saveFiles), "Retry/confirmed Camp changed existing manual or automatic saves.");
        }
        Retire(game);
    }

    private void CheckHistoricalBattleSaveRejected()
    {
        var engine = new BattleEngine(PresentationJson.Load<JsonArray>("res://data/content-packs.json"));
        var oracle = PresentationJson.Load<JsonObject>("res://tests/oracle/grayflag-0.58.json");
        var historical = oracle["finalSave"]!;
        var before = EcmaJson.Stringify(historical);
        var rejected = false;
        try
        {
            engine.LoadSavedBattle(historical);
        }
        catch (StoredDocumentException error) when (error.Message == "unsupported battle save schema 1") { rejected = true; }
        Require(rejected && EcmaJson.Stringify(historical) == before,
            "Historical battle saves must be rejected without migrating their schema or payload.");
    }

    private async Task CheckBusySaveLoad()
    {
        var packs = PresentationJson.Load<JsonArray>("res://data/content-packs.json");
        var engine = new BattleEngine(packs);
        var text = GodotTextCatalog.LoadSimplifiedChinese();
        var presentationText = BattleTextChecks.Session(engine, text);
        var level = BattleTextChecks.OpeningLevel();
        var session = new GrayFlagSession(new(engine, presentationText, new JsonArray()), level);
        var screen = new BattleScreen();
        AddChild(screen);
        screen.Board.AdvanceAnimationsAutomatically = false;
        screen.BindSession(new(text, presentationText.Battle, PortraitCatalogResources.Load(), session, new(AssetCatalog.Load(), EnvironmentCatalog.Load(), engine.Grids.Get("square4"), engine.Catalog, BoardPlane.Dimetric)), level, AuthoredScene.Load("res://data/scenes/c01-01.json"));
        TacticalSceneInputChecks.Move(screen, session);
        Require(screen.IsPresenting && screen.Board.IsPresenting, "Busy-save test requires a real pending animation.");
        // The off-tree host deliberately has no campaign. Even if the Save guard
        // regresses, evaluating campaign.Save() fails before WriteAllText executes.
        // Load only targets the isolated user-data directory supplied by the runner.
        var game = new GrayFlagGame();
        SetField(game, "screen", screen);
        SetField(game, "session", session);
        var savePaths = SavePaths();
        var stamps = savePaths.Select(FileStamp).ToArray();
        var feedback = Field<Label>(screen, "_feedback").Text;
        var messages = screen.RecentMessages.ToArray();
        var revision = session.GetSnapshot().Revision;
        foreach (var method in new[] { "Save", "Load" })
        {
            Invoke(game, method);
            Require(Field<Label>(screen, "_feedback").Text == feedback && screen.RecentMessages.SequenceEqual(messages), $"Busy direct {method} was not ignored.");
        }
        foreach (var key in new[] { Key.F5, Key.F9 })
        {
            game._UnhandledKeyInput(new InputEventKey { Pressed = true, Keycode = key });
            Require(Field<Label>(screen, "_feedback").Text == feedback && screen.RecentMessages.SequenceEqual(messages), $"Busy {key} was not ignored.");
        }
        game._Process(1);
        Require(!Field<AiTurnPacer>(game, "computerPacer").IsRunning, "Busy presentation must not start the AI pacing loop.");
        Require(screen.IsPresenting && session.GetSnapshot().Revision == revision, "Busy save/load altered the committed revision or canceled playback.");
        var invoked = 0;
        // Disabled screen affordances match the application idle policy; the Game
        // guards remain authoritative for shortcuts and direct callers.
        screen.BindApplicationActions(() => Invoke(game, "Save"), () => Invoke(game, "Load"), () => invoked++);
        foreach (var button in Descendants(screen).OfType<Button>().Where(button => new[] { "保存", "读取", "重新开始" }.Contains(button.Text)))
        {
            Press(button);
            await Layout();
        }
        Require(invoked == 0 && !Descendants(screen).OfType<ConfirmationDialog>().Any(dialog => dialog.Visible), "Busy screen restart was not ignored.");
        Require(Field<Label>(screen, "_feedback").Text == feedback && screen.RecentMessages.SequenceEqual(messages), "Busy application save/load button bypassed the Game guard.");
        Require(savePaths.Select(FileStamp).SequenceEqual(stamps), "Busy Save/Load changed manual/autosave files or their temporary files.");
        for (var step = 0; step < 100 && screen.IsPresenting; step++)
            screen.Board.AdvancePresentation(0.1);
        Require(!screen.IsPresenting && screen.DisplayedRevision == revision, "Busy gates prevented normal timeline settlement.");
        screen.BindApplicationActions(() => invoked++);
        var oldSave = Descendants(screen).OfType<Button>().Single(button => button.Text == "保存");
        Press(oldSave);
        Require(invoked == 0, "Save must defer until popup dispatch completes.");
        await Layout();
        Require(invoked == 1, "Settled screen did not restore application actions.");
        Press(oldSave);
        screen.BindApplicationActions(() => invoked += 10);
        Press(oldSave);
        await Layout();
        Require(invoked == 1, "Rebinding application buttons in the same session left an old Save callback active.");
        var newSave = Descendants(screen).OfType<Button>().Single(button => button.Text == "保存");
        Press(newSave);
        await Layout();
        Require(invoked == 11, "The replacement application button did not use the fresh binding.");
        Press(newSave);
        newSave.GetParent().RemoveChild(newSave);
        Press(newSave);
        await Layout();
        Require(invoked == 11, "An individually detached application button invoked its old callback.");
        newSave.QueueFree();
        game.Free();
        Retire(screen);
    }

    private async Task Layout()
    {
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    private async Task CheckPrebattleAutosave()
    {
        var userData = RequireIsolatedUserData();
        string SaveFile(string constant)
        {
            var resource = (string)typeof(GrayFlagGame).GetField(constant, BindingFlags.Static | BindingFlags.NonPublic)!.GetRawConstantValue()!;
            var path = System.IO.Path.GetFullPath(ProjectSettings.GlobalizePath(resource));
            Require(path.StartsWith(userData + System.IO.Path.DirectorySeparatorChar, StringComparison.Ordinal), "Save path escapes isolated user data.");
            Require(!System.IO.File.Exists(path) && !System.IO.File.Exists(path + ".tmp"), "Autosave fixture refuses to overwrite an existing save or temporary save.");
            return path;
        }
        var manualPath = SaveFile("SavePath");
        var automaticPath = SaveFile("CampaignSavePath");
        Require(manualPath != automaticPath, "Automatic and manual save paths must be separate.");
        var game = new GrayFlagGame { ProcessMode = ProcessModeEnum.Disabled };
        AddChild(game);
        try
        {
            var campaign = Field<GrayFlagCampaign>(game, "campaign");
            // This generated manual-save fixture is intentionally distinct from
            // the later battle-node snapshot. Only isolated temporary files are allowed.
            var manual = EcmaJson.Stringify(campaign.Save());
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(manualPath)!);
            System.IO.File.WriteAllText(manualPath, manual);
            var manualStamp = FileStamp(manualPath);
            while (campaign.Node()["type"]!.GetValue<string>() != "battle")
            {
                if (campaign.Node()["type"]!.GetValue<string>() == "choice")
                    campaign.Choose(campaign.Choices()[0]!["id"]!.GetValue<string>());
                else
                    campaign.Advance();
            }
            var clean = campaign.Save()["campaign"]!.AsObject();
            var cleanText = StableSave(clean);
            Require(!campaign.HasPendingBattle && campaign.Battle is null && clean["state"]!["pendingBattle"] is null,
                "Autosave fixture must begin at a clean battle node without a pending request.");
            Invoke(game, "ShowStaging");
            var staging = Field<Control>(game, "view") as CampaignStagingScreen ?? throw new Exception("Clean battle node did not show staging.");
            var start = Buttons(staging).Single(button => button.Name == "StartBattle");
            Require(!System.IO.File.Exists(automaticPath) && StableSave(campaign.Save()["campaign"]!.AsObject()) == cleanText,
                "Merely showing staging must not autosave or begin the battle.");
            Press(start);
            Invoke(game, "ShowStaging");
            Press(start);
            await Layout();
            Require(!campaign.HasPendingBattle && StableSave(campaign.Save()["campaign"]!.AsObject()) == cleanText
                && !System.IO.File.Exists(automaticPath), "Queued stale Start survived staging replacement or wrote a save.");
            staging = Field<Control>(game, "view") as CampaignStagingScreen ?? throw new Exception("Staging replacement failed.");
            start = Buttons(staging).Single(button => button.Name == "StartBattle");
            var earliestSave = DateTimeOffset.FromUnixTimeMilliseconds(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            Press(start);
            Press(start);
            Require(!campaign.HasPendingBattle && ReferenceEquals(Field<Control>(game, "view"), staging)
                && !System.IO.File.Exists(automaticPath), "Start mutated the campaign or save inside native button dispatch.");
            await Layout();
            var latestSave = DateTimeOffset.UtcNow;
            Require(campaign.HasPendingBattle && campaign.Battle is not null && Field<Control>(game, "view") is BattleScreen,
                "Starting from staging did not begin the pending battle.");
            Require(System.IO.File.Exists(automaticPath) && !System.IO.File.Exists(automaticPath + ".tmp"),
                "Starting did not finish the atomic automatic-save write.");
            var automatic = System.IO.File.ReadAllText(automaticPath);
            var saved = EcmaJson.Parse(automatic)!.AsObject();
            Require(StableSave(saved) == cleanText, "Automatic save is not the exact clean pre-BeginBattle document apart from its save timestamp.");
            Require(DateTimeOffset.TryParse(saved["savedAt"]!.GetValue<string>(), out var savedAt)
                && savedAt >= earliestSave && savedAt <= latestSave, "Automatic save timestamp is not from the explicit Start action.");
            Require(!saved.ContainsKey("request") && !saved.ContainsKey("battle") && saved["state"]!["pendingBattle"] is null
                && !saved.ContainsKey("events") && !saved.ContainsKey("atCamp"), "Automatic save contains a pending request, battle, or battle events.");
            Require(System.IO.File.ReadAllText(manualPath) == manual && FileStamp(manualPath) == manualStamp,
                "Prebattle autosave overwrote the separate manual save.");
            var automaticStamp = FileStamp(automaticPath);
            var active = campaign.Battle;
            var activeView = Field<Control>(game, "view");
            var activeSave = StableSave(campaign.Save());
            await Layout();
            Require(ReferenceEquals(campaign.Battle, active) && ReferenceEquals(Field<Control>(game, "view"), activeView)
                && StableSave(campaign.Save()) == activeSave && FileStamp(automaticPath) == automaticStamp,
                "Repeated stale Start restarted the battle or rewrote the automatic save.");

            Invoke(game, "ExitBattle");
            Require(campaign.AtCamp && campaign.HasPendingBattle && Field<Control>(game, "view") is CampaignStagingScreen,
                "Exiting the battle did not retain its request at camp.");
            var campView = Field<Control>(game, "view");
            var campSave = StableSave(campaign.Save());
            var staleReenter = Buttons(campView).Single(button => button.Name == "StartBattle");
            Press(staleReenter);
            Invoke(game, "ShowStaging");
            Press(staleReenter);
            campView = Field<Control>(game, "view");
            await Layout();
            Require(campaign.AtCamp && ReferenceEquals(Field<Control>(game, "view"), campView)
                && StableSave(campaign.Save()) == campSave && FileStamp(automaticPath) == automaticStamp,
                "Queued stale Start navigated from the new camp binding or rewrote its save.");
            var reenter = Buttons(campView).Single(button => button.Name == "StartBattle");
            Press(reenter);
            Press(reenter);
            Require(campaign.AtCamp && ReferenceEquals(Field<Control>(game, "view"), campView),
                "Camp reentry ran inside native button dispatch.");
            await Layout();
            Require(!campaign.AtCamp && campaign.HasPendingBattle && campaign.Battle is not null && Field<Control>(game, "view") is BattleScreen,
                "Camp reentry did not resume the retained battle request.");
            Require(System.IO.File.ReadAllText(automaticPath) == automatic && FileStamp(automaticPath) == automaticStamp,
                "Camp reentry overwrote the clean automatic save with a pending-battle document.");
            Require(System.IO.File.ReadAllText(manualPath) == manual && FileStamp(manualPath) == manualStamp
                && !System.IO.File.Exists(manualPath + ".tmp") && !System.IO.File.Exists(automaticPath + ".tmp"),
                "Camp reentry changed the manual save or left a temporary save.");
            var reentered = campaign.Battle;
            var reenteredView = Field<Control>(game, "view");
            await Layout();
            Require(ReferenceEquals(campaign.Battle, reentered) && ReferenceEquals(Field<Control>(game, "view"), reenteredView)
                && FileStamp(automaticPath) == automaticStamp, "Stale camp Start replayed reentry or rewrote the clean automatic save.");
        }
        finally { Retire(game); }
    }

    private string RequireIsolatedUserData()
    {
        var configured = System.Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        Require(!string.IsNullOrWhiteSpace(configured) && System.IO.Path.IsPathFullyQualified(configured),
            "Save regression requires explicit isolated XDG_DATA_HOME; real user saves are never test targets.");
        var temporaryRoot = System.IO.Path.GetFullPath(System.IO.Path.GetTempPath()).TrimEnd(System.IO.Path.DirectorySeparatorChar);
        var isolatedRoot = System.IO.Path.GetFullPath(configured!).TrimEnd(System.IO.Path.DirectorySeparatorChar);
        var relative = System.IO.Path.GetRelativePath(temporaryRoot, isolatedRoot);
        Require(!System.IO.Path.IsPathFullyQualified(relative) && relative.Split(System.IO.Path.DirectorySeparatorChar)[0].StartsWith("empire-", StringComparison.Ordinal),
            "Save regression requires a generated empire-* directory below the system temporary directory.");
        var userData = System.IO.Path.GetFullPath(ProjectSettings.GlobalizePath("user://")).TrimEnd(System.IO.Path.DirectorySeparatorChar);
        Require(userData.StartsWith(isolatedRoot + System.IO.Path.DirectorySeparatorChar, StringComparison.Ordinal),
            "Godot user data does not honor the isolated XDG_DATA_HOME.");
        for (var directory = new System.IO.DirectoryInfo(userData); directory is not null && directory.FullName != temporaryRoot; directory = directory.Parent)
            Require(!directory.Exists || (directory.Attributes & System.IO.FileAttributes.ReparsePoint) == 0,
                "Save regression refuses symbolic links in the isolated user-data path.");
        return userData;
    }

    private static string StableSave(JsonObject document)
    {
        // Save envelopes timestamp serialization, not campaign/battle mutations.
        var copy = document.DeepClone().AsObject();
        if (copy.ContainsKey("state"))
            copy["savedAt"] = "2026-10-20T00:00:00.000Z";
        else
            copy["campaign"]!["savedAt"] = "2026-10-20T00:00:00.000Z";
        if (copy["battle"] is JsonObject battle)
            battle["savedAt"] = "2026-10-20T00:00:00.000Z";
        return EcmaJson.Stringify(copy);
    }

    private static T Field<T>(object instance, string name) => (T)(typeof(GrayFlagGame).IsInstanceOfType(instance)
        ? typeof(GrayFlagGame).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(instance)!
        : typeof(BattleScreen).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(instance)!);
    private static void SetField(object instance, string name, object? value) =>
        typeof(GrayFlagGame).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(instance, value);
    private static void Invoke(object instance, string name) =>
        typeof(GrayFlagGame).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(instance, null);
    private void Check(string name, Action test)
    {
        try
        {
            test();
        }
        catch (Exception error) { failures.Add(name + ": " + error); }
    }
    private async Task Check(string name, Func<Task> test)
    {
        try
        {
            await test();
        }
        catch (Exception error) { failures.Add(name + ": " + error); }
    }
    private void Require(bool condition, string message)
    {
        assertions++;
        if (!condition)
            throw new InvalidOperationException(message);
    }
    private static string FileStamp(string path)
    {
        var file = new System.IO.FileInfo(path);
        return file.Exists ? $"{file.Length}:{file.LastWriteTimeUtc.Ticks}" : "<absent>";
    }
    private static string[] SavePaths() => typeof(GrayFlagGame).GetFields(BindingFlags.Static | BindingFlags.NonPublic)
        .Where(field => field.IsLiteral && field.FieldType == typeof(string))
        .Select(field => field.GetRawConstantValue() as string).Where(value => value?.StartsWith("user://", StringComparison.Ordinal) == true)
        .SelectMany(value => new[] { ProjectSettings.GlobalizePath(value!), ProjectSettings.GlobalizePath(value!) + ".tmp" }).ToArray();
    private static string SaveFileState(string path) => FileStamp(path) + ":" +
        (System.IO.File.Exists(path) ? System.IO.File.ReadAllText(path) : "");
    private static ConfirmationDialog CampConfirmation(Node root) => Descendants(root).OfType<ConfirmationDialog>()
        .Single(dialog => dialog.Name == "CampConfirmation" && !dialog.IsQueuedForDeletion() && dialog.Visible);
    private static IEnumerable<Button> CompletionButtons(Node root) => Buttons(root)
        .Where(button => button.Name == "Settle" || button.Name == "Retry" || button.Name == "Exit");
    private static void Press(Button button) => button.EmitSignal(Button.SignalName.Pressed);
    private static IEnumerable<Node> Descendants(Node root)
    {
        foreach (var child in root.GetChildren())
        {
            yield return child;
            foreach (var descendant in Descendants(child))
                yield return descendant;
        }
    }
    private static IEnumerable<Button> Buttons(Node root) => Descendants(root).OfType<Button>();
    private void RequireMetrics(BattleResultScreen screen, CampaignBattleSummary expected)
    {
        var group = screen.FindChild("ResultMetrics", true, false)
            ?? throw new InvalidOperationException("The settled summary needs visible battle metrics.");
        var labels = Descendants(group).OfType<Label>().Where(label => label.IsVisibleInTree()).ToArray();
        foreach (var metric in expected.Metrics)
            Require(labels.Any(label => label.Text == metric.Label)
                && labels.Count(label => label.AccessibilityName == metric.Label
                    && label.Text == metric.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)) == 1,
                $"The visible result must associate {metric.Label} with its canonical value.");
    }

    private static IEnumerable<string> Labels(Node root) => Descendants(root).OfType<Label>().Select(label => label.Text);
    private static void Retire(Node node)
    {
        node.GetParent()?.RemoveChild(node);
        node.QueueFree();
    }
}
