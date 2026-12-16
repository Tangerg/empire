using Godot;
using System.Text.Json.Nodes;
using Empire.Core.Engine;
using Empire.Core;
using Empire.Core.Campaign;
using Empire.Core.Geometry;
using Empire.Presentation;
using Empire.Presentation.Feedback;
using Empire.Localization;

namespace Empire.Application;

/// <summary>Thin native application flow. Canonical aggregates own every gameplay transition.</summary>
public partial class GrayFlagGame : Node
{
    private BattleEngine engine = null!;
    private GameText text = null!;
    private SessionPresentationText presentationText = null!;
    private BattleText battleText = null!;
    private JsonArray packs = null!;
    private GrayFlagCampaign campaign = null!;
    private StoryDocument stories = null!;
    private JsonObject definition = null!;
    private JsonArray levels = null!;
    private JsonObject presentation = null!;
    private NarrativePresentationDocument narrative = null!;
    private PortraitCatalog portraits = null!;
    private GrayFlagSession? session;
    private BattleScreen? screen;
    private Control? view;
    private readonly AiTurnPacer computerPacer = new();
    private bool resultOffered;
    private TextureRect? fieldHandoff;
    private long lifecycleGeneration;
    private Window? applicationWindow;
    private Vector2I inheritedWindowMinimum;
    private static readonly Vector2I BattleWindowMinimum = new(960, 640);

    public override void _EnterTree()
    {
        applicationWindow = GetWindow();
        inheritedWindowMinimum = applicationWindow.MinSize;
        ApplyWindowMinimum();
    }

    private Vector2I RequiredBattleWindow => new(Math.Max(inheritedWindowMinimum.X, BattleWindowMinimum.X),
        Math.Max(inheritedWindowMinimum.Y, BattleWindowMinimum.Y));

    private bool CanDisplayBattle()
    {
        if (DisplayServer.GetName() == "headless")
            return true;
        var window = applicationWindow!;
        var fullscreen = window.Mode is Window.ModeEnum.Fullscreen or Window.ModeEnum.ExclusiveFullscreen;
        var available = fullscreen ? DisplayServer.ScreenGetSize(window.CurrentScreen)
            : DisplayServer.ScreenGetUsableRect(window.CurrentScreen).Size
                - (window.GetSizeWithDecorations() - window.Size);
        return available.X >= RequiredBattleWindow.X && available.Y >= RequiredBattleWindow.Y;
    }

    private void ApplyWindowMinimum()
    {
        if (!IsInstanceValid(applicationWindow))
            return;
        var window = applicationWindow!;
        var minimum = view is BattleScreen ? RequiredBattleWindow : inheritedWindowMinimum;
        var oldSize = window.Size;
        window.MinSize = minimum;
        if (view is BattleScreen && window.Mode == Window.ModeEnum.Windowed
            && (oldSize.X < minimum.X || oldSize.Y < minimum.Y))
        {
            window.Size = new Vector2I(Math.Max(oldSize.X, minimum.X), Math.Max(oldSize.Y, minimum.Y));
            window.MoveToCenter();
        }
    }

    public override void _ExitTree()
    {
        lifecycleGeneration++;
        computerPacer.Cancel();
        screen?.SetApplicationBusy(false);
        if (IsInstanceValid(applicationWindow))
            applicationWindow!.MinSize = inheritedWindowMinimum;
        applicationWindow = null;
    }
    private const string SavePath = "user://grayflag-campaign-save.json";
    internal const string CampaignSavePath = "user://grayflag-campaign-autosave.json";

    public override void _Ready()
    {
        if (GetParent() == GetTree().Root && PackageChecks.StartRequestedCheck(GetTree()))
            return;
        AutoTranslateMode = AutoTranslateModeEnum.Disabled;
        TranslationServer.SetLocale(GodotTextCatalog.Locale);
        text = GodotTextCatalog.LoadSimplifiedChinese();
        packs = PresentationJson.Load<JsonArray>("res://data/content-packs.json");
        engine = new BattleEngine(packs);
        definition = PresentationJson.Load<JsonObject>("res://data/grayflag-campaign.json");
        levels = PresentationJson.Load<JsonArray>("res://data/grayflag-campaign-levels.json");
        stories = StoryDocument.Load(text);
        presentationText = SessionPresentationText.Compose(new SessionTextRules(engine, text, stories.IdentityNameKeys), levels,
            Godot.FileAccess.GetFileAsString("res://data/grayflag-battle-text.json"),
            Godot.FileAccess.GetFileAsString("res://data/grayflag-content-text.json"));
        battleText = presentationText.Battle;
        presentation = PresentationJson.Load<JsonObject>("res://data/grayflag-staging.json");
        portraits = PortraitCatalogResources.Load();
        narrative = NarrativePresentationDocument.Load(text, portraits);
        campaign = NewCampaign();
        foreach (var unit in definition["initial"]!["roster"]!.AsArray())
            IdentityNames.Resolve(text, stories.IdentityNameKeys, unit!["id"]!.GetValue<string>());
        ShowMenu();
    }

    public override void _Process(double delta) => ProcessBattle(Time.GetTicksMsec());

    private void ProcessBattle(double nowMilliseconds)
    {
        if (!IsInsideTree() || fieldHandoff is not null || session is null || (resultOffered && session.IsConcluded))
            return;
        if (screen is { } currentScreen)
        {
            var currentSession = session;
            computerPacer.Tick(nowMilliseconds, currentSession.IsComputerTurn, currentScreen.IsPresenting,
                () => currentSession.AdvanceComputerStep(currentScreen.AppendMessage)
                    ?? throw new Empire.Core.DomainInvariantException("AI turn changed before its synchronous commit"),
                () =>
                {
                    currentScreen.Refresh();
                    return currentScreen.IsPresenting;
                }, currentScreen.SetApplicationBusy);
            if (!ReferenceEquals(session, currentSession) || !ReferenceEquals(screen, currentScreen))
                return;
            if (computerPacer.IsRunning || currentScreen.IsPresenting)
                return;
        }
        if (session.IsConcluded)
        {
            resultOffered = true;
            ShowBattleCompletion(session, screen);
        }
    }

    private async void ShowBattleCompletion(GrayFlagSession expectedSession, BattleScreen? finishedScreen)
    {
        var report = campaign.BattleSummary();
        var journal = finishedScreen?.RecentMessages.ToArray() ?? Array.Empty<string>();
        var state = expectedSession.Snapshot();
        var twinHills = state["levelId"]!.GetValue<string>() == "c01-01";
        Texture2D? completionFrame = null;
        if (twinHills && finishedScreen is not null && DisplayServer.GetName() != "headless")
        {
            DismissViewNotices();
            completionFrame = await finishedScreen.CaptureFinishedField();
            if (!IsInsideTree() || !ReferenceEquals(session, expectedSession) || !ReferenceEquals(screen, finishedScreen))
                return;
        }
        var result = new BattleResultScreen();
        screen = null;
        SetView(result);
        var headingKey = state["conclusion"]!["team"] is null
            ? "battle.result.draw"
            : report.Outcome == "victory" ? "battle.result.victory" : "battle.result.defeat";
        result.ShowCompletion(text, text.Format(headingKey),
            report.CompletionReason, report.Outcome == "victory",
            () =>
            {
                if (!ReferenceEquals(session, expectedSession) || !ReferenceEquals(view, result))
                    return;
                var openingHealth = campaign.OpeningRosterHealth();
                campaign.FinishBattle();
                session = null;
                var saved = TryPersistCampaign();
                var summary = new BattleResultScreen();
                SetView(summary);
                var stateAfter = campaign.Snapshot();
                var rosterResult = CampaignRosterResult.Create(text, presentationText.IdentityNameKeys,
                    openingHealth, Empire.Core.Determinism.EcmaJson.ToElement(stateAfter));
                var summaryShell = BattleResultScreen.SummaryShell(
                    NarrativeContext.FromCampaign(text, portraits, narrative, stateAfter), report.Summary.Chapter, twinHills);
                summary.ShowResult("victory", report.Summary,
                    () =>
                    {
                        if (ReferenceEquals(view, summary))
                            ShowNode();
                    },
                    summaryShell,
                    () =>
                    {
                        if (ReferenceEquals(view, summary))
                            ShowMenu();
                    },
                    rosterResult, field: twinHills);
                if (!saved)
                    Notify(text.Format("error.campaign.settlement_save_failed"));
            },
            () =>
            {
                if (!ReferenceEquals(session, expectedSession) || !ReferenceEquals(view, result))
                    return;
                campaign.RestartBattle();
                resultOffered = false;
                ShowBattle("");
            },
            () =>
            {
                if (ReferenceEquals(session, expectedSession)
                    && ReferenceEquals(view, result))
                    ExitBattle();
            }, journal, field: twinHills, completionFrame: completionFrame);
    }

    public override void _UnhandledKeyInput(InputEvent input)
    {
        if (!IsInsideTree() || fieldHandoff is not null || input is not InputEventKey { Pressed: true, Echo: false, CtrlPressed: false, AltPressed: false, MetaPressed: false } key)
            return;
        if (key.Keycode == Key.F5)
            Save();
        if (key.Keycode == Key.F9)
            Load();
    }

    private void DismissViewNotices()
    {
        // Root-owned notices belong to the outgoing view, not the next scene.
        foreach (var notice in GetChildren().OfType<AcceptDialog>())
        {
            notice.Hide();
            RemoveChild(notice);
            notice.QueueFree();
        }
    }

    private void SetView(Control next)
    {
        DismissViewNotices();
        computerPacer.Cancel();
        if (view is BattleScreen previousBattle)
            previousBattle.SetApplicationBusy(false);
        if (view is not null)
        {
            RemoveChild(view);
            view.QueueFree();
        }
        view = next;
        AddChild(next);
        ApplyWindowMinimum();
    }

    private GrayFlagCampaign NewCampaign(JsonObject? state = null) => new(new(engine, presentationText), definition, levels, state);

    private bool TryPersistCampaign()
    {
        try
        {
            CampaignSlotStorage.Save(definition, campaign.Snapshot(), ProjectSettings.GlobalizePath(CampaignSavePath));
            return true;
        }
        catch (SaveStorageException error)
        {
            GD.PushWarning(error.ToString());
            return false;
        }
    }

    private void ShowMenu()
    {
        screen = null;
        session = null;
        resultOffered = false;
        var loaded = CampaignSlotStorage.Load(engine.UnitContentIssues, definition, ProjectSettings.GlobalizePath(CampaignSavePath));
        if (loaded.Rejected is { } rejection)
            GD.PushWarning($"Campaign autosave rejected: {rejection}");
        var projection = CampaignMenu.Create(text, loaded, Empire.Core.Determinism.EcmaJson.ToElement(presentation));
        var menu = new CampaignMenuScreen();
        SetView(menu);
        var generation = lifecycleGeneration;
        bool CurrentMenu() => generation == lifecycleGeneration && IsInsideTree() && menu.IsInsideTree() && ReferenceEquals(view, menu);
        void StartNew()
        {
            if (!CurrentMenu())
                return;
            try
            {
                CampaignSlotStorage.ClearForNewCampaign(ProjectSettings.GlobalizePath(CampaignSavePath));
                campaign = NewCampaign();
                ShowNode();
            }
            catch (SaveStorageException error)
            {
                GD.PushWarning(error.ToString());
                ShowMenu();
                Notify(text.Format("error.campaign.start_failed"));
            }
        }
        menu.ShowMenu(projection, () =>
        {
            if (!CurrentMenu() || loaded.State is null)
                return;
            var candidate = NewCampaign(loaded.State);
            if (candidate.HasPendingBattle && !candidate.AtCamp && !CanDisplayBattle())
            {
                ShowMenu();
                Notify(text.Format("error.battle.window_too_small"));
                return;
            }
            campaign = candidate;
            ShowNode();
        }, () =>
        {
            if (!CurrentMenu())
                return;
            if (loaded.State is null)
            {
                StartNew();
                return;
            }
            var dialog = new ConfirmationDialog { Title = text.Format("ui.menu.restart"), DialogText = projection.ReplacePrompt };
            CampaignUiStyle.ConfigureDialog(dialog, text.Format("ui.menu.confirm_restart"), field: true);
            dialog.GetCancelButton().Text = text.Format("ui.common.cancel");
            var handled = false;
            dialog.Confirmed += () =>
            {
                if (handled)
                    return;
                handled = true;
                dialog.QueueFree();
                StartNew();
            };
            void Cancel()
            {
                if (handled)
                    return;
                handled = true;
                dialog.QueueFree();
                if (CurrentMenu())
                    ShowMenu();
            }
            dialog.Canceled += Cancel;
            dialog.CloseRequested += Cancel;
            menu.AddChild(dialog);
            CampaignUiStyle.OpenDialog(dialog);
        });
    }

    private void AdvanceCampaign(Action transition, int storyBeatIndex = 0)
    {
        try
        {
            transition();
        }
        catch (CampaignActionException error)
        {
            GD.PushWarning(error.ToString());
            ShowNode(storyBeatIndex: storyBeatIndex);
            Notify(text.Format("error.campaign.action_failed"));
            return;
        }
        var saved = TryPersistCampaign();
        ShowNode(storyBeatIndex: storyBeatIndex);
        if (!saved)
            Notify(text.Format("error.campaign.continuation_save_failed"));
    }

    private sealed record PreparedCampaignView(Control View, BattleScreen? Screen = null, GrayFlagSession? Session = null);

    private bool CurrentView(GrayFlagCampaign owner, Control control) => IsInsideTree() &&
        control.IsInsideTree() && ReferenceEquals(campaign, owner) && ReferenceEquals(view, control);

    private T PrepareMounted<T>(T next, Action<T> configure) where T : Control
    {
        next.Visible = false;
        next.ProcessMode = ProcessModeEnum.Disabled;
        AddChild(next);
        try
        {
            configure(next);
            return next;
        }
        catch
        {
            RemoveChild(next);
            next.Free();
            throw;
        }
    }

    private void Activate(GrayFlagCampaign owner, PreparedCampaignView prepared)
    {
        var previous = view;
        var shaderBindings = prepared.Screen?.Board.InstanceShaders;
        TextureRect? hold = null;
        if (previous is BattleScreen && shaderBindings is { HasStagedBindings: true })
        {
            using var image = GetViewport().GetTexture().GetImage();
            if (image is null || image.IsEmpty())
            {
                RemoveChild(prepared.View);
                prepared.View.Free();
                throw new InvalidOperationException("Could not retain the current field while replacing it.");
            }
            hold = new TextureRect
            {
                Name = "FieldHandoff",
                Texture = ImageTexture.CreateFromImage(image),
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                MouseFilter = Control.MouseFilterEnum.Stop,
                ZIndex = 4096
            };
            AddChild(hold);
            hold.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        }

        DismissViewNotices();
        computerPacer.Cancel();
        if (view is BattleScreen previousBattle)
            previousBattle.SetApplicationBusy(false);
        if (view is not null)
        {
            RemoveChild(view);
            view.QueueFree();
        }
        campaign = owner;
        view = prepared.View;
        screen = prepared.Screen;
        session = prepared.Session;
        resultOffered = false;
        ApplyWindowMinimum();
        if (hold is not null)
        {
            fieldHandoff = hold;
            PresentAfterRetirement(previous!, prepared.View, shaderBindings!, hold);
        }
        else
        {
            shaderBindings?.Attach();
            view.Visible = true;
            view.ProcessMode = ProcessModeEnum.Inherit;
        }
    }

    private async void PresentAfterRetirement(Control previous, Control next, FieldShaderBindings bindings, TextureRect hold)
    {
        bool Current() => IsInstanceValid(this) && IsInsideTree() && ReferenceEquals(view, next) && ReferenceEquals(fieldHandoff, hold);
        // Removal from the tree is not a release of the canvas-item uniform slots.
        while (IsInstanceValid(previous))
        {
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            if (!Current()) return;
        }
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        if (!Current()) return;
        bindings.Attach();
        next.Visible = true;
        // Keep the old plate until the fully lit new field has a completed frame.
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        if (!Current()) return;
        RemoveChild(hold);
        hold.QueueFree();
        fieldHandoff = null;
        next.ProcessMode = ProcessModeEnum.Inherit;
    }

    private void ShowNode(string? battleLogMessage = null, int storyBeatIndex = 0) => Activate(campaign, PrepareNode(campaign, battleLogMessage, storyBeatIndex));

    private PreparedCampaignView PrepareNode(GrayFlagCampaign owner, string? battleLogMessage = null, int storyBeatIndex = 0)
    {
        var node = owner.Node();
        var type = node["type"]!.GetValue<string>();
        if (type == "battle")
            return !owner.HasPendingBattle || owner.AtCamp ? PrepareStaging(owner) : PrepareBattle(owner, battleLogMessage);
        var story = PrepareMounted(new StoryScreen(), next =>
        {
            var presentation = node["presentation"]?.GetValue<string>();
            var state = owner.Snapshot();
            var context = NarrativeContext.FromCampaign(text, portraits, narrative, state);
            bool Current() => CurrentView(owner, next);
            if (type == "choice")
                next.ShowChoice(stories.Choices.Single(value => value.Id == presentation),
                    owner.Choices().Select(value => value!["id"]!.GetValue<string>()).ToArray(), context,
                    id =>
                    {
                        if (Current())
                            AdvanceCampaign(() => owner.Choose(id));
                    },
                    () =>
                    {
                        if (Current())
                            ShowMenu();
                    });
            else
                next.ShowStory(stories.Stories.Single(value => value.Id == presentation), stories.IdentityNameKeys, context, type == "ending",
                    () =>
                    {
                        if (Current())
                            AdvanceCampaign(owner.Advance);
                    },
                    () =>
                    {
                        if (!Current())
                            return;
                        if (owner.Snapshot()["status"]!.GetValue<string>() == "active")
                            AdvanceCampaign(owner.Advance, next.BeatIndex);
                        else
                            ShowMenu();
                    }, () =>
                    {
                        if (Current())
                            ShowMenu();
                    }, initialBeatIndex: storyBeatIndex);
        });
        return new(story);
    }

    private void ShowStaging() => Activate(campaign, PrepareStaging(campaign));

    private PreparedCampaignView PrepareStaging(GrayFlagCampaign owner)
    {
        var projection = CampaignStaging.Create(new CampaignStagingText(text, battleText, id => IdentityNames.Resolve(text, stories.IdentityNameKeys, id)), portraits,
            Empire.Core.Determinism.EcmaJson.ToElement(owner.Snapshot()),
            Empire.Core.Determinism.EcmaJson.ToElement(owner.Node()),
            Empire.Core.Determinism.EcmaJson.ToElement(owner.BattleLevel()),
            Empire.Core.Determinism.EcmaJson.ToElement(presentation), owner.HasPendingBattle, owner.OpeningRosterHealth(), narrative.ScenePortrait);
        var staging = PrepareMounted(new CampaignStagingScreen(), next => next.ShowStaging(projection, Empire.Presentation.Tactical.TacticalHudArt.Load(AssetCatalog.Load(), portraits), () =>
        {
            if (!CurrentView(owner, next))
                return;
            if (!CanDisplayBattle())
            {
                ShowStaging();
                Notify(text.Format("error.battle.window_too_small"));
                return;
            }
            if (!owner.HasPendingBattle)
            {
                try
                {
                    CampaignSlotStorage.Save(definition, owner.Snapshot(), ProjectSettings.GlobalizePath(CampaignSavePath));
                }
                catch (SaveStorageException error)
                {
                    GD.PushWarning(error.ToString());
                    ShowStaging();
                    Notify(text.Format("error.campaign.autosave_before_battle_failed"));
                    return;
                }
            }
            owner.BeginBattle();
            ShowBattle();
        }, () =>
        {
            if (CurrentView(owner, next))
                ShowMenu();
        }));
        return new(staging);
    }

    private void ExitBattle()
    {
        campaign.ExitBattle();
        ShowStaging();
    }

    private void ShowBattle(string? initialLogMessage = null) => Activate(campaign, PrepareBattle(campaign, initialLogMessage));

    private PreparedCampaignView PrepareBattle(GrayFlagCampaign owner, string? initialLogMessage = null)
    {
        var boundSession = owner.Battle ?? throw new CampaignInvariantException("No battle session exists for the active campaign.");
        var level = owner.BattleLevel();
        var id = level["id"]!.GetValue<string>();
        var scenePath = $"res://data/scenes/{id}.json";
        var scene = AuthoredScene.Load(scenePath);
        var registeredLevel = levels.OfType<JsonObject>().Single(value => value["id"]!.GetValue<string>() == id);
        var rendering = BoardSceneRendering.Load(scene, registeredLevel, engine.CreateState(registeredLevel)["map"]!.AsObject());
        var grid = engine.Grids.Get(level["rules"]?["grid"]?.GetValue<string>() ?? "square4");
        var nextScreen = PrepareMounted(new BattleScreen(), next =>
        {
            if (DisplayServer.GetName() != "headless" && screen?.Board.InstanceShaders.Used == true)
                next.Board.InstanceShaders.Stage();
            next.BindSession(
                new(text, battleText, portraits, boundSession, new(
                    AssetCatalog.Load(actorArtPath: scene.ActorArtPath),
                    EnvironmentCatalog.Load(),
                    grid,
                    engine.Catalog, rendering.Plane)),
                level,
                scene,
                initialLogMessage);
            next.ConfigureGround(rendering.Ground);
            next.ConfigureDynamicState();
            var boundGeneration = lifecycleGeneration;
            bool CurrentBattle() => boundGeneration == lifecycleGeneration && CurrentView(owner, next) &&
                ReferenceEquals(session, boundSession) && ReferenceEquals(screen, next);
            next.BindApplicationActions(
                () =>
                {
                    if (CurrentBattle())
                        Save();
                },
                () =>
                {
                    if (CurrentBattle())
                        Load();
                },
                () =>
                {
                    if (!CurrentBattle() || next.IsInputBlocked || fieldHandoff is not null)
                        return;
                    var restarted = NewCampaign();
                    restarted.Load(owner.Save());
                    restarted.RestartBattle();
                    Activate(restarted, PrepareBattle(restarted, ""));
                },
                () =>
                {
                    if (CurrentBattle() && !next.IsInputBlocked)
                        ExitBattle();
                });
        });
        return new(nextScreen, nextScreen, boundSession);
    }

    private void Save()
    {
        // The title projects saved progress; its hidden campaign is not an active game to save.
        if (!IsInsideTree() || fieldHandoff is not null || view is CampaignMenuScreen || computerPacer.IsRunning || screen?.IsInputBlocked == true)
            return;
        try
        {
            SaveFile.WriteDocument(ProjectSettings.GlobalizePath(SavePath), campaign.Save());
            if (session is not null)
                screen?.AppendMessage(text.Format("feedback.save.round_saved", session.Snapshot()["turn"]!.GetValue<int>()));
            if (screen is null)
                Notify(text.Format("feedback.save.completed"));
            else
                screen.ShowFeedback("");
        }
        catch (SaveStorageException error)
        {
            GD.PushWarning(error.ToString());
            Notify(text.Format("error.save.failed"));
        }
    }

    private void Load()
    {
        if (!IsInsideTree() || fieldHandoff is not null || computerPacer.IsRunning || screen?.IsInputBlocked == true)
            return;
        var candidate = NewCampaign();
        try
        {
            candidate.Load(SaveFile.ReadDocument(ProjectSettings.GlobalizePath(SavePath)));
        }
        catch (Exception error) when (error is SaveStorageException or StoredDocumentException)
        {
            GD.PushWarning(error.ToString());
            Notify(text.Format("error.load.failed_unchanged"));
            return;
        }
        if (candidate.HasPendingBattle && !candidate.AtCamp && !CanDisplayBattle())
        {
            Notify(text.Format("error.battle.window_too_small"));
            return;
        }
        var initialLogMessage = candidate.Battle is null
            ? null
            : text.Format("feedback.save.round_loaded", candidate.Battle.Snapshot()["turn"]!.GetValue<int>());
        var prepared = PrepareNode(candidate, initialLogMessage);
        Activate(candidate, prepared);
        if (screen is null)
            Notify(text.Format("feedback.load.completed"));
        else
            screen.ShowFeedback("");
    }

    private void Notify(string message)
    {
        if (screen is not null)
        {
            screen.ShowFeedback(message);
            return;
        }
        var dialog = new AcceptDialog { Title = text.Format("ui.application.title"), DialogText = message };
        CampaignUiStyle.ConfigureDialog(dialog, text.Format("ui.common.close"),
            field: view is CampaignMenuScreen || view is StoryScreen story && story.PresentedStory?.Shell.Art.Cast is not null);
        dialog.Confirmed += dialog.QueueFree;
        dialog.Canceled += dialog.QueueFree;
        dialog.CloseRequested += dialog.QueueFree;
        AddChild(dialog);
        CampaignUiStyle.OpenDialog(dialog);
    }
}
