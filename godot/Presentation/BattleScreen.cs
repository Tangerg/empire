#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using Godot;
using Empire.Core.State;
using Empire.Presentation.Feedback;
using Empire.Presentation.Tactical;
using Empire.Core.Determinism;
using Empire.Localization;

namespace Empire.Presentation;

public sealed record BattleScreenRules(GameText Messages, BattleText BattleText, PortraitCatalog Portraits,
    ITacticalBattleSession Session, BoardViewRules Board);

/// <summary>
/// Thin interactive view. Selection and target mode are local UI state; all legal
/// choices and committed state transitions are owned by the injected session.
/// </summary>
public partial class BattleScreen : Control
{
    private static readonly Color ChromeHeading = new("#efe5d5");
    private ITacticalBattleSession? _session;
    private GameText _text = null!;
    private BattleText _battleText = null!;
    private BattleSnapshot? _snapshot;
    private JsonObject? _state;
    private readonly BoardView _board = new() { Name = "Board" };
    private BoardOverlay _overlay = null!;
    private MiniatureBoardView? _miniature;
    private readonly Control _mapArea;
    private readonly StageLens _lens = new();
    private ColorRect _fieldBackdrop = null!;
    private TextureRect _landscapeBackdrop = null!;
    private readonly Node2D _world;
    private readonly Control _viewportFeedback;
    private BattlefieldCamera? _camera;
    private BattlefieldGestures? _gestures;
    // Only actual map input establishes pointer ownership. Keyboard focus clears it.
    private CameraPoint? _pointerMapPosition;
    private long _pointerBoundaryGeneration;
    private Button _zoomOut = null!;
    private Button _zoomIn = null!;
    private Label _turn = null!;
    private TacticalSelectionController? _tactical;
    private long _tacticalBinding;
    private bool _applicationBusy;
    private TacticalHud _hud = null!;
    private TacticalHudPresentation _hudProfile = TacticalHudPresentation.Default;
    private long _hudApplyGeneration;
    private readonly List<(Button Button, string Tooltip)> _idleActions = new();
    public bool IsInputBlocked => _presenting || _applicationBusy;
    public TacticalSelection? Selection => _tactical?.Selection;
    private Window? _inputWindow;
    private Label _feedback = null!;
    private PanelContainer _feedbackPanel = null!;
    private double _feedbackSeconds;
    private Label _eventLog = null!;
    private readonly BattleLog _messages = new();
    public System.Collections.Generic.IReadOnlyList<string> RecentMessages => _messages.Recent();
    private Label _coverage = null!;
    private VBoxContainer _globalOrders = null!;
    private GridContainer _applicationActions = null!;
    private PopupPanel _systemMenu = null!;
    private Button _systemMenuButton = null!;
    private AcceptDialog _battleLogDialog = null!;
    private RichTextLabel _battleLogText = null!;
    private Label _battleLogHint = null!;
    private Button _battleLogEntry = null!;
    private int _battleLogOpeningBinding = -1;
    private long _toastGeneration;
    private ConfirmationDialog _restartConfirmation = null!;
    private ConfirmationDialog? _campConfirmation;
    private Action? _restart;
    private Action? _restartRequest;
    private bool _built;
    private bool _bound;
    private bool _presenting;
    private int _presentationGeneration;
    private int _bindingGeneration;
    private long _presentedRevision = -1;
    public bool IsPresenting => _presenting;

    public BattleScreen()
    {
        // Board is configurable before BindSession and must already belong to this screen
        // if preparing its external dependencies fails before the interface is built.
        _mapArea = new Control
        {
            Name = "MapArea",
            ClipContents = true,
            MouseFilter = MouseFilterEnum.Stop
        };
        _mapArea.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(_mapArea);
        _world = new Node2D { Name = "World" };
        _mapArea.AddChild(_world);
        _world.AddChild(_board);
        _mapArea.AddChild(_lens);
        _lens.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _viewportFeedback = new Control
        {
            Name = "ViewportFeedback",
            ZIndex = 3999,
            MouseFilter = MouseFilterEnum.Ignore,
            FocusMode = FocusModeEnum.None
        };
        _mapArea.AddChild(_viewportFeedback);
        _viewportFeedback.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
    }

    public override void _EnterTree()
    {
        _inputWindow = GetWindow();
        _inputWindow.MouseExited += LeaveWindowContext;
    }

    private void LeaveWindowContext()
    {
        _gestures?.Cancel();
        _pointerMapPosition = null;
        var boundary = ++_pointerBoundaryGeneration;
        var leavingDossier = _built && _hud.DossierVisible;
        Callable.From(() =>
        {
            if (!GodotObject.IsInstanceValid(this) || !IsInsideTree() || boundary != _pointerBoundaryGeneration)
                return;
            // An owned embedded dossier receives native window focus on opening.
            // That transfer is not an exit from the game's inspection context.
            // A close click may return focus before this deferred boundary runs.
            if (_built && (_hud.OwnsWindowFocus || (leavingDossier && GetWindow().HasFocus())))
                return;
            ClearPointerContext();
        }).CallDeferred();
    }

    private void ClearPointerContext()
    {
        _gestures?.Cancel();
        _pointerMapPosition = null;
        _pointerBoundaryGeneration++;
        HoverField(null);
    }

    public override void _ExitTree()
    {
        if (_inputWindow is not null)
            _inputWindow.MouseExited -= LeaveWindowContext;
        _inputWindow = null;
        _bindingGeneration++;
        _tacticalBinding++;
        _tactical = null;
        _focusedObjective = null;
        _gestures?.Dispose();
        _gestures = null;
        _pointerMapPosition = null;
        _camera = null;
        _presentationGeneration++;
        _presenting = false;
        _bound = false;
        _feedbackSeconds = 0;
        _board.CancelPresentation();
    }

    public BoardView Board => _board;
    public int? SelectedUnitId => _tactical?.Selection.UnitId;
    public long? DisplayedRevision => _snapshot?.Revision;

    public override void _Ready()
    {
        ResizeHud();
        ResizeCamera();
    }

    public override void _Process(double delta)
    {
        if (!_built)
            return;
        RefreshApplicationActions();
        if (_bound)
        {
            Vector2? Contact(BoardCell? cell) => cell is { } at ? _board.Projection.CellContact(new(at.X, at.Y)) : null;
            var action = _tactical?.Selection;
            _lens.Focus(_board, Contact(action?.Destination), Contact(action?.PreviewTarget?.Cell));
        }
        if (_bound && _feedbackSeconds > 0 && !IsInputBlocked && !HasVisibleWindow && _feedbackPanel.IsVisibleInTree())
        {
            _feedbackSeconds = Math.Max(0, _feedbackSeconds - delta);
            if (_feedbackSeconds == 0)
                ShowFeedback("");
        }
        if (_bound && _camera?.ApplyPendingZoom() == true)
            ApplyCamera();
        var zoomBlocked = !_bound || IsInputBlocked || _camera is null;
        _zoomOut.Disabled = zoomBlocked || _camera!.Zoom <= _camera.MinimumAllowedZoom;
        _zoomIn.Disabled = zoomBlocked || _camera!.Zoom >= _camera.ZoomLimit;
    }

    public override void _Notification(int what)
    {
        if (what == NotificationApplicationFocusOut)
            ClearPointerContext();
        else if (what == NotificationWMWindowFocusOut)
            LeaveWindowContext();
    }

    public override void _Input(InputEvent input)
    {
        // Godot can send an outside-dismissal event to this window before hiding
        // its popup. Consume it before either HUD controls or the map can act.
        if (_built && HasVisibleWindow && input is InputEventMouse or InputEventScreenTouch or InputEventScreenDrag or InputEventGesture)
        {
            GetViewport().SetInputAsHandled();
            return;
        }
        // Source shortcuts are window-level, before focused controls consume Tab,
        // arrows or Space. The handled marker also prevents a second unhandled pass.
        if (input is InputEventKey)
        {
            _UnhandledKeyInput(input);
            return;
        }
        if (!_bound || IsInputBlocked || _gestures?.ActivePointerId is null)
            return;
        // An active board gesture owns its release even after crossing a HUD panel.
        switch (input)
        {
            case InputEventMouseMotion motion when _gestures.ActivePointerId == 0:
                _gestures.PointerMove(0, TrackPointer(ViewportToMap(motion.Position)));
                GetViewport().SetInputAsHandled();
                break;
            case InputEventMouseButton mouse when _gestures.ActivePointerId == 0:
                if (mouse.ButtonIndex is MouseButton.WheelUp or MouseButton.WheelDown or MouseButton.WheelLeft or MouseButton.WheelRight)
                    MapInput(mouse, ViewportToMap(mouse.Position));
                else if (mouse.Canceled)
                    _gestures.Cancel(0);
                else if (!mouse.Pressed && SourceButton(mouse.ButtonIndex) is { } button)
                {
                    // Godot updates native hover before _Input, including captured
                    // releases. Capture ends the gesture but cannot click through UI.
                    var hovered = GetViewport().GuiGetHoveredControl();
                    var allowClick = hovered is null || hovered == _mapArea;
                    _gestures.PointerUp(0, button, TrackPointer(ViewportToMap(mouse.Position)), allowClick);
                    if (!allowClick)
                        _pointerMapPosition = null;
                }
                GetViewport().SetInputAsHandled();
                break;
            case InputEventScreenDrag drag when _gestures.ActivePointerId == drag.Index + 1:
                _gestures.PointerMove(drag.Index + 1, ViewportToMap(drag.Position));
                GetViewport().SetInputAsHandled();
                break;
            case InputEventScreenTouch touch when _gestures.ActivePointerId == touch.Index + 1:
                if (touch.Canceled)
                    _gestures.Cancel(touch.Index + 1);
                else if (!touch.Pressed)
                    _gestures.PointerUp(touch.Index + 1, 0, ViewportToMap(touch.Position));
                GetViewport().SetInputAsHandled();
                break;
        }
    }

    public void BindSession(BattleScreenRules rules, JsonObject level, AuthoredScene authoredScene, string? initialLogMessage = null)
    {
        var text = rules.Messages;
        var battleText = rules.BattleText;
        var session = rules.Session;
        ArgumentNullException.ThrowIfNull(session);
        _text = text;
        _battleText = battleText;
        AutoTranslateMode = AutoTranslateModeEnum.Disabled;
        _hudProfile = TacticalHudPresentation.Resolve(authoredScene);
        BuildInterface();
        _landscapeBackdrop.Texture = BoardSceneRendering.LoadBackdrop(authoredScene);
        _landscapeBackdrop.Material = BoardSceneRendering.LoadBackdropGrade(authoredScene);
        _landscapeBackdrop.Visible = _landscapeBackdrop.Texture is not null;
        _lens.Configure(authoredScene.StageLensPath);
        _bindingGeneration++;
        _tacticalBinding++;
        _tactical = null;
        _focusedObjective = null;
        _gestures?.Dispose();
        _gestures = null;
        _pointerMapPosition = null;
        _camera = null;
        _restart = null;
        _restartRequest = null;
        _restartConfirmation.Hide();
        DismissCampConfirmation();
        _battleLogDialog.Hide();
        _systemMenu.Hide();
        _pointerBoundaryGeneration++;
        _presentationGeneration++;
        _presenting = false;
        _board.CancelPresentation();
        _snapshot = null;
        _presentedRevision = session.Revision;
        _board.Configure(rules.Board, level, authoredScene);
        if (_miniature is not null)
        {
            _mapArea.RemoveChild(_miniature);
            _miniature.QueueFree();
            _miniature = null;
        }
        if (authoredScene.MiniatureScenePath is { } miniaturePath)
        {
            if (authoredScene.PaintedGroundPath is not null || authoredScene.AssembledGroundPath is not null)
                throw new InvalidOperationException("Miniature scenes cannot also select a painted ground renderer.");
            _miniature = new MiniatureBoardView(rules.Board.Content);
            _mapArea.AddChild(_miniature);
            _mapArea.MoveChild(_miniature, 0);
            _miniature.LoadAuthoredScene(miniaturePath);
        }
        _world.Visible = _miniature is null;
        _viewportFeedback.Visible = _miniature is null;
        _overlay.ConfigureDecorations(authoredScene.BoardDecorationPath, authoredScene.BattleArt?.Markers?.Objective,
            authoredScene.ProjectedMoveStops);
        _hud.ConfigureArt(TacticalHudArt.Load(rules.Board.Assets, rules.Portraits, _hudProfile.IconOverridesPath));
        _hud.ConfigurePresentation(_hudProfile);
        // Match the objective column and bottom tray. A deeper inset covered
        // the last archer's feet at the minimum supported opening size.
        var right = _hudProfile.InlaidChrome ? 14 : 26;
        var bottom = _hudProfile.InlaidChrome ? 10 : 30;
        OverlayRect(_globalOrders, 1, 1, 1, 1, -right - 158, -bottom - 98, -right, -bottom);
        _feedbackPanel.AddThemeStyleboxOverride("panel", _hudProfile.InlaidChrome
            ? TacticalHudStyle.ReceiptPlate(_hudProfile, 8)
            : TacticalHudStyle.Panel("#29251ef2", 10, "#a98b57"));
        _feedback.AddThemeColorOverride("font_color", _hudProfile.InlaidChrome ? TacticalHudStyle.Ink : new Color("#dfad94"));
        _feedback.HorizontalAlignment = _hudProfile.InlaidChrome ? HorizontalAlignment.Center : HorizontalAlignment.Left;
        Theme = _hudProfile.PlainSurfaces ? TacticalHudStyle.CreatePlain(_hudProfile) : TacticalHudStyle.Create();
        ConfigureFeedbackLayout();
        _session = session;
        _tactical = new TacticalSelectionController(_session.GetTacticalQueries(_tacticalBinding),
            _hudProfile.ConfirmSingleTargetAbilities);
        _applicationBusy = false;
        _bound = true;
        ShowFeedback("");
        _messages.Clear();
        AppendMessage(initialLogMessage ?? session.GetSnapshot().InitialLogMessage ?? "");
        Refresh();
        var state = session.GetSnapshot().State;
        var fallback = new CameraPoint(_board.FieldSize.X / 2, _board.FieldSize.Y / 2);
        var focus = BattlefieldFocus.Initial(state, CellCenter, fallback);
        if (authoredScene.OpeningFocus is { } opening)
        {
            if (opening.Length != 2 || !_tactical.InteractiveCells.Contains(new BoardCell(opening[0], opening[1])))
                throw new InvalidOperationException("Authored opening focus must identify one playable canonical cell.");
            focus = CellCenter(new CameraPoint(opening[0], opening[1]));
        }
        _camera = new BattlefieldCamera(new(_board.FieldSize.X, _board.FieldSize.Y), new(74, 62, 74, 74), focus,
            frameInitialGround: authoredScene.PixelGroundPath is not null || authoredScene.CartoonGroundPath is not null || authoredScene.PaintedGroundPath is not null || authoredScene.AssembledGroundPath is not null,
            initialZoom: authoredScene.OpeningZoom ?? BattlefieldCamera.InitialZoom, zoomLimit: authoredScene.ZoomLimit ?? BattlefieldCamera.MaximumZoom, pixelArt: authoredScene.PixelGroundPath is not null,
            openingSpan: authoredScene.OpeningSpan);
        _gestures = new BattlefieldGestures(new(ProjectMapPoint, PressField, HoverField, () => HoverField(null), delta => { _camera?.Pan(delta); ApplyCamera(); }, notches => QueueZoom(notches * .1)));
        ResizeCamera();
    }

    internal async Task<Texture2D?> CaptureFinishedField()
    {
        SetApplicationBusy(true);
        _systemMenu.Hide();
        _battleLogDialog.Hide();
        _restartConfirmation.Hide();
        DismissCampConfirmation();
        foreach (var node in GetChildren().OfType<CanvasItem>())
            if (node != _fieldBackdrop && node != _landscapeBackdrop && node != _mapArea)
                node.Hide();
        _viewportFeedback.Hide();
        _overlay.Hide();

        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        if (!GodotObject.IsInstanceValid(this) || !IsInsideTree())
            return null;
        using var frame = GetViewport().GetTexture().GetImage();
        return frame is not null && !frame.IsEmpty() ? ImageTexture.CreateFromImage(frame) : null;
    }

    public void ConfigureGround(BoardGroundFactory createGround)
    {
        if (_miniature is not null)
            return;
        _board.ConfigureGround(createGround);
        if (_state is not null)
            Refresh();
    }

    public void ConfigureDynamicState()
    {
        if (_miniature is not null)
            return;
        _board.ConfigureDynamicState();
        if (_state is not null)
            Refresh();
    }

    public void BindApplicationActions(Action? onSave = null, Action? onLoad = null, Action? onRestart = null, Action? onExit = null)
    {
        BuildInterface();
        _idleActions.Clear();
        Clear(_applicationActions);
        _restartRequest = null;
        _restartConfirmation.Hide();
        DismissCampConfirmation();
        var generation = ++_bindingGeneration;
        var session = _session;
        var pending = false;
        bool Current() => GodotObject.IsInstanceValid(this) && _bound && IsInsideTree() && generation == _bindingGeneration && ReferenceEquals(session, _session);
        _restart = onRestart is null ? null : () => { if (Current() && !IsInputBlocked && _campConfirmation is null) onRestart(); };
        void AddAction(string text, Action callback, bool requireIdle = false, bool destructive = false, string shortcut = "")
        {
            Button button = null!;
            button = Button(text, () =>
            {
                if (pending || _campConfirmation is not null || !button.IsInsideTree() || !Current() || (requireIdle && IsInputBlocked))
                    return;
                pending = true;
                _systemMenu.Hide();
                // Navigation can unmount this native Window; finish its input dispatch first.
                Callable.From(() =>
                {
                    try
                    {
                        if (Current() && GodotObject.IsInstanceValid(button) && button.IsInsideTree()
                            && (!requireIdle || !IsInputBlocked))
                            callback();
                    }
                    finally { pending = false; }
                }).CallDeferred();
            });
            button.AutowrapMode = TextServer.AutowrapMode.Off;
            button.CustomMinimumSize = new Vector2(140, 44);
            button.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            if (requireIdle)
                _idleActions.Add((button, shortcut.Length == 0 ? "" : text + " · " + shortcut));
            if (destructive)
            {
                button.AddThemeStyleboxOverride("normal", TacticalHudStyle.Panel("#382923", 10, "#795844"));
                button.AddThemeStyleboxOverride("hover", TacticalHudStyle.Panel("#50352b", 10, "#b58160"));
                button.AddThemeColorOverride("font_color", new Color("#dfb49a"));
            }
            _applicationActions.AddChild(button);
        }
        AddAction(_text.Format("ui.battle.log"), OpenBattleLog);
        if (onSave is not null)
            AddAction(_text.Format("ui.battle.save"), onSave, true, shortcut: "F5");
        if (onLoad is not null)
            AddAction(_text.Format("ui.battle.load"), onLoad, true, shortcut: "F9");
        if (onRestart is not null)
            AddAction(_text.Format("ui.battle.restart"), () =>
            {
                _restartRequest = _restart;
                CampaignUiStyle.OpenDialog(_restartConfirmation);
                // This runs after the opening input dispatch; destructive confirmation is never the default key target.
                _restartConfirmation.GetCancelButton().GrabFocus();
            }, true, true);
        if (onExit is not null)
            AddAction(_text.Format("ui.battle.camp"), () =>
            {
                _restartRequest = null;
                _restartConfirmation.Hide();
                var dialog = new ConfirmationDialog
                {
                    Name = "CampConfirmation",
                    Title = _text.Format("ui.battle.camp_title"),
                    DialogText = _text.Format("ui.battle.camp_warning"),
                    CancelButtonText = _text.Format("ui.common.cancel")
                };
                CampaignUiStyle.ConfigureDialog(dialog, _text.Format("ui.battle.camp_confirm"), _hudProfile.FrameArtPath is not null);
                _campConfirmation = dialog;
                CampaignUiStyle.OpenConfirmation(this, dialog,
                    () => Current() && !IsInputBlocked && (_campConfirmation is null || ReferenceEquals(_campConfirmation, dialog)), onExit,
                    () =>
                    {
                        if (ReferenceEquals(_campConfirmation, dialog))
                            _campConfirmation = null;
                    }, _systemMenuButton);
            }, true, true);
        RefreshApplicationActions();
    }

    private void DismissCampConfirmation()
    {
        if (_campConfirmation is not { } dialog)
            return;
        _campConfirmation = null;
        dialog.Hide();
        RemoveChild(dialog);
        dialog.QueueFree();
    }

    private void RefreshApplicationActions()
    {
        foreach (var (button, tooltip) in _idleActions)
        {
            button.Disabled = !_bound || IsInputBlocked;
            button.TooltipText = button.Disabled ? _text.Format("ui.battle.busy_actions") : tooltip;
        }
    }

    public void AppendMessage(string message) => AppendMessage(message, completedEvent: false);

    private void AppendMessage(string message, bool completedEvent)
    {
        if (message.Length == 0)
            return;
        BuildInterface();
        var previousEntries = _battleLogDialog.Visible ? _messages.Recent() : [];
        _messages.Add(message);
        if (_battleLogDialog.Visible)
        {
            var bar = _battleLogText.GetVScrollBar();
            var readingPosition = bar.Value;
            var follow = readingPosition >= bar.MaxValue - bar.Page - 1;
            var entries = _messages.Recent();
            // When the bounded journal evicts its oldest run, keep the same retained
            // receipt under the reader rather than the same now-shifted pixel offset.
            if (!follow && previousEntries.Length > 1 && entries[0] == previousEntries[1])
                readingPosition = Math.Max(0, readingPosition - _battleLogText.GetParagraphOffset(previousEntries[0].Count(character => character == '\n') + 2));
            _battleLogText.ScrollFollowing = follow;
            _battleLogText.Text = string.Join("\n\n", entries);
            if (!follow)
            {
                _battleLogText.GetContentHeight();
                bar.Value = readingPosition;
            }
        }
        _eventLog.Text = completedEvent && _hudProfile.SplitExchange
            ? _text.Format("ui.battle.completed_event_receipt", message) : message;
        if (_hudProfile.PartyAlignedReceipts)
            ConfigureFeedbackLayout();
        _eventLog.Visible = true;
        var toast = ++_toastGeneration;
        if (!IsInsideTree())
        {
            _eventLog.Visible = false;
            return;
        }
        GetTree().CreateTimer(3).Timeout += () =>
        {
            if (GodotObject.IsInstanceValid(this) && IsInsideTree() && toast == _toastGeneration)
                _eventLog.Visible = false;
        };
    }

    private void OpenBattleLog()
    {
        if (!_bound || !IsInsideTree())
            return;
        _battleLogText.ScrollFollowing = true;
        _battleLogText.Text = _messages.Recent().Length == 0 ? _text.Format("ui.battle.log_empty") : string.Join("\n\n", _messages.Recent());
        var width = Math.Min(640, (int)Size.X - 48);
        var maximumHeight = Math.Min(420, (int)Size.Y - 80);
        // Measure native wrapped text at its final width; FitContent would grow a long journal beyond its viewport.
        _battleLogDialog.Size = new Vector2I(width, maximumHeight);
        var height = Math.Clamp(_battleLogText.GetContentHeight() + 100, 160, maximumHeight);
        _battleLogOpeningBinding = _bindingGeneration;
        _battleLogDialog.PopupCentered(new Vector2I(width, height));
        _battleLogText.GrabFocus();
    }

    public void ShowFeedback(string message, bool transient = false)
    {
        BuildInterface();
        _feedbackSeconds = transient && message.Length > 0 ? 3 : 0;
        _feedback.Text = message;
        if (transient)
            PlaceAcknowledgement();
        else
            OverlayRect(_feedbackPanel, .5f, 1, .5f, 1, -240, -304, 240, -250);
        _feedback.Visible = message.Length > 0;
        RefreshFeedbackVisibility();
        _feedback.TooltipText = message;
    }

    private void PlaceAcknowledgement()
    {
        // A committed action can immediately unlock a command tray. Keep the
        // receipt in the real gap beside it, never over the next legal command.
        if (_hudProfile.InlaidChrome && _hud.ActiveOrderSurface is { Visible: true } orders)
        {
            var left = orders.GetRect().End.X + 8;
            var right = _globalOrders.GetRect().Position.X - 8;
            var width = Math.Min(400, right - left);
            if (width >= 165)
            {
                var x = Math.Clamp((Size.X - width) / 2, left, right - width);
                OverlayRect(_feedbackPanel, 0, 1, 0, 1, x, -110, x + width, -56);
                return;
            }
            var edge = Math.Min(-110, orders.OffsetTop - 8);
            OverlayRect(_feedbackPanel, .5f, 1, .5f, 1, -200, edge - 54, 200, edge);
            return;
        }
        OverlayRect(_feedbackPanel, .5f, 1, .5f, 1, -200, -110, 200, -56);
    }

    private static bool VisibleWindow(Window window) => IsInstanceValid(window) && window.IsInsideTree() && window.Visible;

    private bool HasVisibleWindow => _hud.DossierVisible || VisibleWindow(_systemMenu) || VisibleWindow(_battleLogDialog)
        || VisibleWindow(_restartConfirmation) || (_campConfirmation is { } camp && VisibleWindow(camp));

    private void RefreshFeedbackVisibility()
    {
        if (IsInstanceValid(_feedbackPanel))
            _feedbackPanel.Visible = _feedback.Visible && !_presenting && !_hud.DossierVisible && !VisibleWindow(_systemMenu) && !VisibleWindow(_battleLogDialog);
    }

    /// <summary>Allows the application root to refresh after an external session transition.</summary>
    public void Refresh()
    {
        if (!_bound || _session is null || !IsInsideTree())
            return;
        var next = _session.GetSnapshot();
        if (_presenting && next.Revision == _presentedRevision)
            return;
        if (next.Transition is { } transition && transition.Revision == next.Revision && next.Revision > _presentedRevision)
        {
            _presentedRevision = next.Revision;
            PresentCommitted(next, transition);
            return;
        }
        if (_presenting)
        {
            _presentationGeneration++;
            _presenting = false;
            _board.CancelPresentation();
            RefreshFeedbackVisibility();
        }
        ApplySnapshot(next);
    }

    private async void PresentCommitted(BattleSnapshot next, BattlePresentationTransition transition)
    {
        var generation = ++_presentationGeneration;
        var session = _session;
        if (_miniature is null || _gestures?.IsDragging != true)
            _gestures?.Cancel();
        _board.CancelPresentation();
        _presenting = true;
        RefreshFeedbackVisibility();
        if (_miniature is not null)
            RevealMiniatureTransition(transition);
        else if (BattlefieldFocus.CommandDestination(transition, CellCenter) is { } destination)
        {
            if (_camera is { PixelArt: true }) _camera.Reveal(destination, 40 * _camera.Zoom);
            else _camera?.CenterOn(destination);
            ApplyCamera();
        }
        else if (BattlefieldFocus.StationaryAttack(transition, CellCenter) is { } attack)
        {
            // Keep both committed endpoints inside the unobscured viewport, with room for actor clips.
            _camera?.FrameBounds(new(Math.Min(attack.Source.X, attack.Target.X), Math.Min(attack.Source.Y, attack.Target.Y)),
                new(Math.Max(attack.Source.X, attack.Target.X), Math.Max(attack.Source.Y, attack.Target.Y)), 96);
            ApplyCamera();
        }
        else if (BattlefieldFocus.PlayerAttack(transition, CellCenter) is { } playerAttack)
            RevealPlayerAction(playerAttack.Source, playerAttack.Target);
        var receiptCameraPosition = _camera?.Position;
        var receiptCameraZoom = _camera?.Zoom;
        _snapshot = next;
        SynchronizeTactical(next);
        UpdateTactical();
        try
        {
            var settled = await _board.PresentTransitionAsync(_viewportFeedback, transition, next.VisibleUnitIds);
            if (generation != _presentationGeneration || _board.IsExiting || !IsInsideTree() || !ReferenceEquals(_session, session))
                return;
            var current = session!.GetSnapshot();
            if (settled && current.Revision == next.Revision)
            {
                // BoardView owns settlement of an accepted playback. Adopt that exact
                // revision for screen/UI state without replacing its finished projection.
                SynchronizeSnapshot(next, ReadSnapshotState(next));
                if (_miniature is not null && HumanHandback(transition.Before, next.State)
                    && _camera?.Position == receiptCameraPosition && _camera?.Zoom == receiptCameraZoom
                    && _gestures?.ActivePointerId is null)
                    RevealMiniatureHandback(next.State);
            }
            else
                ApplySnapshot(current);
        }
        catch (MissingArtResourceException error)
        {
            if (generation != _presentationGeneration || _board.IsExiting || !IsInsideTree() || !ReferenceEquals(_session, session))
                return;
            ApplySnapshot(session!.GetSnapshot());
            ShowFeedback(_text.Format("error.presentation.playback_failed"));
            GD.PushWarning(error.ToString());
        }
        finally
        {
            // A child board exits before this parent; its cancellation may resume us synchronously.
            if (generation == _presentationGeneration && !_board.IsExiting && IsInsideTree())
            {
                _presenting = false;
                RefreshFeedbackVisibility();
                UpdateTactical();
            }
        }
    }

    private void RevealPlayerAction(CameraPoint source, CameraPoint target)
    {
        // One envelope for player previews and committed clips: actor silhouettes and HUD clearance.
        _camera?.RevealBounds(new(Math.Min(source.X, target.X) - 64, Math.Min(source.Y, target.Y) - 64),
            new(Math.Max(source.X, target.X) + 64, Math.Max(source.Y, target.Y) + 64), 60);
        ApplyCamera();
    }

    private static JsonObject ReadSnapshotState(BattleSnapshot snapshot) =>
        Empire.Core.Determinism.EcmaJson.Parse(snapshot.State.GetRawText()) as JsonObject
            ?? throw new InvalidOperationException("Battle session returned a non-object state.");

    private void ApplySnapshot(BattleSnapshot next)
    {
        if (_session is null)
            return;
        var state = ReadSnapshotState(next);
        _board.RenderState(state, next.VisibleUnitIds);
        SynchronizeSnapshot(next, state);
    }

    private void SynchronizeSnapshot(BattleSnapshot next, JsonObject state)
    {
        _snapshot = next;
        _presentedRevision = next.Revision;
        _state = state;
        _miniature?.Render(_board.Projection, state, next.VisibleUnitIds);
        SynchronizeTactical(next);
        if (_gestures?.ActivePointerId is null && _pointerMapPosition is { } pointer)
            HoverField(ProjectMapPoint(pointer));
        _overlay.ShowPublicState(_board.Projection, _tactical!.InteractiveCells, _snapshot.VisibleCells, _snapshot.Incoming);
        UpdateHeader();
        UpdateTactical();
        _coverage.Text = _miniature is not null ? "" : !_board.SurfaceReady ? _text.Format("ui.battle.surface_pending")
            : _board.RenderingIssueCount > 0 ? _text.Format("ui.battle.artwork_issues", _board.RenderingIssueCount) : "";
        _coverage.TooltipText = "";
        _coverage.Visible = _coverage.Text.Length > 0;
    }

    private void BuildInterface()
    {
        if (_built)
            return;
        if (_text is null)
            throw new InvalidOperationException("Bind the battle text dependencies before building the screen.");
        _built = true;
        _board.ActorContactPresented += (id, logical) => _miniature?.PresentContact(id, logical);
        _board.ActorPosePresented += sample => _miniature?.PresentPose(sample);
        _board.EventPresented += (transition, index) =>
        {
            if (_presenting && _bound && IsInsideTree() && transition.Revision == _presentedRevision)
            {
                AppendMessage(transition.EventDescriptions[index], completedEvent: true);
                _miniature?.PresentEvent(transition.Events[index]);
            }
        };
        _board.PresentationRepaintRequested += () =>
        {
            if (!_presenting || !_bound || _session is null || !IsInsideTree())
                return;
            var current = _session.GetSnapshot();
            if (current.Revision != _presentedRevision)
                return;
            _state = Empire.Core.Determinism.EcmaJson.Parse(current.State.GetRawText())!.AsObject();
            UpdateHeader();

        };
        Theme = TacticalHudStyle.Create();
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        // Material layers use negative world depths; a default-Z UI backdrop would cover them.
        _fieldBackdrop = new ColorRect
        {
            Name = "Backdrop",
            Color = new Color("#151e19"),
            ZIndex = -4096,
            MouseFilter = MouseFilterEnum.Ignore
        };
        _fieldBackdrop.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(_fieldBackdrop);
        MoveChild(_fieldBackdrop, 0);
        _landscapeBackdrop = new TextureRect
        {
            Name = "LandscapeBackdrop", ZIndex = -4096, MouseFilter = MouseFilterEnum.Ignore,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered,
            TextureFilter = TextureFilterEnum.Linear, Visible = false
        };
        AddChild(_landscapeBackdrop);
        MoveChild(_landscapeBackdrop, 1);
        _landscapeBackdrop.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _overlay = new BoardOverlay { Name = "LegalTargets", ZIndex = 3000 };
        _world.AddChild(_overlay);
        _mapArea.GuiInput += MapInput;
        _mapArea.Resized += ResizeCamera;
        VisibilityChanged += ResizeCamera;
        _mapArea.MouseExited += () =>
        {
            _pointerMapPosition = null;
            var boundary = ++_pointerBoundaryGeneration;
            var stamp = _tactical?.Stamp;
            // Godot clears its old hovered control before MouseExited and installs
            // the new one afterwards. Resolve ownership after that input dispatch.
            Callable.From(() =>
            {
                if (!GodotObject.IsInstanceValid(this) || !IsInsideTree() || boundary != _pointerBoundaryGeneration
                    || stamp is not { } expected || _tactical is null || _tactical.Stamp != expected)
                    return;
                var hovered = GetViewport().GuiGetHoveredControl();
                if (Current(expected) && _gestures?.ActivePointerId is null
                    && _tactical.Selection.Kind is TacticalSelectionKind.Target or TacticalSelectionKind.Tactic
                    && _tactical.Selection.PreviewTarget is not null && hovered is not null && _hud.IsAncestorOf(hovered))
                    return;
                _gestures?.PointerLeave();
            }).CallDeferred();
        };
        _hud = new TacticalHud { Name = "TacticalHud", ZIndex = 4000 };
        _hud.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _hud.IntentRequested += HandleHudIntent;
        _hud.DossierVisibilityChanged += RefreshFeedbackVisibility;
        _hud.DisclosureClosed += section =>
        {
            if (section == "objectives" && _focusedObjective is not null)
                UpdateTactical();
        };
        AddChild(_hud);
        var heading = new HBoxContainer { ZIndex = 4001 };
        AddChild(heading);
        OverlayRect(heading, 1, 0, 1, 0, -252, 12, -14, 50);
        var cameraControls = new HBoxContainer { Name = "CameraControls" };
        _zoomOut = Button("−", () => QueueZoom(-.15));
        _zoomIn = Button("+", () => QueueZoom(.15));
        _zoomOut.Name = "ZoomOut";
        _zoomIn.Name = "ZoomIn";
        _zoomOut.CustomMinimumSize = _zoomIn.CustomMinimumSize = new Vector2(38, 38);
        _zoomOut.TooltipText = _text.Format("ui.battle.zoom_out");
        _zoomIn.TooltipText = _text.Format("ui.battle.zoom_in");
        cameraControls.AddChild(_zoomOut);
        cameraControls.AddChild(_zoomIn);
        heading.AddChild(cameraControls);
        _systemMenu = new PopupPanel { Name = "SystemMenu" };
        _systemMenu.AddThemeStyleboxOverride("panel", new StyleBoxEmpty());
        AddChild(_systemMenu);
        _systemMenu.VisibilityChanged += RefreshFeedbackVisibility;
        _battleLogDialog = new AcceptDialog
        {
            Name = "BattleLogDialog",
            Title = _text.Format("ui.battle.log"),
            OkButtonText = _text.Format("ui.common.close"),
            MinSize = new Vector2I(360, 160)
        };
        CampaignUiStyle.ConfigureDialog(_battleLogDialog, _text.Format("ui.common.close"), _hudProfile.FrameArtPath is not null);
        AddChild(_battleLogDialog);
        _battleLogDialog.VisibilityChanged += RefreshFeedbackVisibility;
        _battleLogDialog.VisibilityChanged += () =>
        {
            if (!IsInstanceValid(_battleLogDialog) || _battleLogDialog.Visible)
                return;
            var binding = _battleLogOpeningBinding;
            Callable.From(() =>
            {
                if (IsInstanceValid(this) && IsInsideTree() && _bound && binding == _bindingGeneration
                    && IsInstanceValid(_battleLogDialog) && !_battleLogDialog.Visible
                    && IsInstanceValid(_battleLogEntry) && _battleLogEntry.IsVisibleInTree())
                    _battleLogEntry.GrabFocus();
            }).CallDeferred();
        };
        _battleLogText = new RichTextLabel
        {
            Name = "BattleLogText",
            BbcodeEnabled = false,
            ScrollActive = true,
            ScrollFollowing = true,
            SelectionEnabled = true,
            AutowrapMode = TextServer.AutowrapMode.WordSmart
        };
        _battleLogText.AddThemeColorOverride("default_color", TacticalHudStyle.Ink);
        _battleLogText.AddThemeFontSizeOverride("normal_font_size", 15);
        _battleLogText.AddThemeStyleboxOverride("focus", TacticalHudStyle.Panel("#00000000", 0, "#dec383"));
        var logBody = new VBoxContainer { Name = "BattleLogBody" };
        logBody.AddThemeConstantOverride("separation", 8);
        _battleLogDialog.AddChild(logBody);
        _battleLogText.SizeFlagsVertical = SizeFlags.ExpandFill;
        logBody.AddChild(_battleLogText);
        _battleLogHint = new Label
        {
            Name = "BattleLogReadingHint",
            Text = _text.Format("ui.battle.log_reading_hint"),
            HorizontalAlignment = HorizontalAlignment.Right,
            MouseFilter = MouseFilterEnum.Ignore
        };
        _battleLogHint.AddThemeFontSizeOverride("font_size", 12);
        _battleLogHint.AddThemeColorOverride("font_color", TacticalHudStyle.Muted);
        logBody.AddChild(_battleLogHint);
        var logEntry = Button(_text.Format("ui.battle.log"), OpenBattleLog);
        _battleLogEntry = logEntry;
        logEntry.Name = "BattleLogButton";
        logEntry.CustomMinimumSize = new Vector2(72, 38);
        heading.AddChild(logEntry);
        var systemPanel = new DispatchPanel { FieldStage = _hudProfile.FrameArtPath is not null, CustomMinimumSize = new Vector2(350, 0) };
        _systemMenu.AddChild(systemPanel);
        var systemBody = new VBoxContainer();
        systemBody.AddThemeConstantOverride("separation", 14);
        systemPanel.AddChild(systemBody);
        var systemHeading = new HBoxContainer();
        systemBody.AddChild(systemHeading);
        var systemTitle = Text(_text.Format("ui.battle.system"), 20, TacticalHudStyle.Ink);
        systemTitle.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        systemHeading.AddChild(systemTitle);
        var closeSystem = Button(_text.Format("ui.common.cancel") + "  Esc", () => _systemMenu.Hide());
        closeSystem.AutowrapMode = TextServer.AutowrapMode.Off;
        closeSystem.CustomMinimumSize = new Vector2(94, 38);
        systemHeading.AddChild(closeSystem);
        _applicationActions = new GridContainer { Name = "ApplicationActions", Columns = 2 };
        _applicationActions.AddThemeConstantOverride("h_separation", 10);
        _applicationActions.AddThemeConstantOverride("v_separation", 10);
        systemBody.AddChild(_applicationActions);
        var system = Button(_text.Format("ui.battle.system"), () =>
        {
            RefreshApplicationActions();
            _systemMenu.PopupCentered();
            closeSystem.GrabFocus();
        });
        _systemMenuButton = system;
        system.Name = "SystemMenuButton";
        system.CustomMinimumSize = new Vector2(72, 38);
        heading.AddChild(system);
        _turn = Text(_text.Format("ui.battle.unbound"), 18, new Color("#c9c4bc"));
        _turn.Visible = false; // Full turn/limit/side context lives in the command rail.
        heading.AddChild(_turn);
        _restartConfirmation = new ConfirmationDialog
        {
            Title = _text.Format("ui.battle.restart_title"),
            DialogText = _text.Format("ui.battle.restart_warning"),
            OkButtonText = _text.Format("ui.battle.restart"),
            CancelButtonText = _text.Format("ui.common.cancel")
        };
        CampaignUiStyle.ConfigureDialog(_restartConfirmation, _text.Format("ui.battle.restart"), _hudProfile.FrameArtPath is not null);
        _restartConfirmation.Confirmed += () =>
        {
            var request = _restartRequest;
            _restartRequest = null;
            if (_bound && IsInsideTree())
                request?.Invoke();
        };
        _restartConfirmation.Canceled += () => _restartRequest = null;
        AddChild(_restartConfirmation);
        Resized += ResizeHud;
        _globalOrders = new VBoxContainer { Name = "GlobalOrders", Alignment = BoxContainer.AlignmentMode.End, ZIndex = 4001 };
        AddChild(_globalOrders);
        _feedbackPanel = new PanelContainer { Name = "FeedbackPanel", ZIndex = 4001, MouseFilter = MouseFilterEnum.Ignore, Visible = false };
        AddChild(_feedbackPanel);
        _feedback = Wrapped("");
        _feedback.Name = "BattleFeedback";
        _feedback.MaxLinesVisible = 2;
        _feedback.ZIndex = 4001;
        _feedback.MouseFilter = MouseFilterEnum.Ignore;
        _feedbackPanel.AddChild(_feedback);
        _eventLog = Wrapped("");
        _eventLog.Name = "BattleEventLog";
        _eventLog.AddThemeFontSizeOverride("font_size", 14);
        _eventLog.MaxLinesVisible = 2;
        _eventLog.AddThemeColorOverride("font_color", TacticalHudStyle.Muted);
        _eventLog.ZIndex = 4001;
        _eventLog.MouseFilter = MouseFilterEnum.Ignore;
        _eventLog.AddThemeColorOverride("font_shadow_color", new Color("#15130c"));
        _eventLog.AddThemeConstantOverride("shadow_outline_size", 2);
        AddChild(_eventLog);
        _coverage = Wrapped("");
        _coverage.Name = "ArtworkNotice";
        _coverage.AddThemeFontSizeOverride("font_size", 12);
        _coverage.AddThemeColorOverride("font_color", new Color("#ada69d"));
        _coverage.AddThemeColorOverride("font_shadow_color", new Color("#15130c"));
        _coverage.AddThemeConstantOverride("shadow_outline_size", 2);
        _coverage.ZIndex = 4001;
        _coverage.MouseFilter = MouseFilterEnum.Ignore;
        _coverage.Visible = false;
        AddChild(_coverage);
        _eventLog.Resized += PositionPixelCoverage;
        ConfigureFeedbackLayout();
        ResizeHud();
    }

    private void ConfigureFeedbackLayout()
    {
        if (_eventLog is null)
            return;
        if (_feedbackSeconds > 0 && _hudProfile.InlaidChrome) PlaceAcknowledgement();
        // The label owns its backing: a disappearing receipt never leaves a stale plate.
        if (_hudProfile.PartyAlignedReceipts)
        {
            var rect = _hud.ReceiptBounds(Size.X);
            OverlayRect(_eventLog, 0, 0, 0, 0, rect.Position.X, rect.Position.Y, rect.End.X, rect.End.Y);
            if (!_eventLog.HasThemeStyleboxOverride("normal"))
                _eventLog.AddThemeStyleboxOverride("normal", TacticalHudStyle.ReceiptPlate(_hudProfile, 5));
            _eventLog.AddThemeColorOverride("font_color", TacticalHudStyle.Ink);
            _eventLog.VerticalAlignment = VerticalAlignment.Center;
            _eventLog.HorizontalAlignment = _coverage.HorizontalAlignment = HorizontalAlignment.Center;
            PositionPixelCoverage();
        }
        else if (_hudProfile.PixelChrome)
        {
            RestoreEventLogStyle();
            OverlayRect(_eventLog, .5f, 0, .5f, 0, -190, 112, 190, 144);
            OverlayRect(_coverage, .5f, 0, .5f, 0, -190, 148, 190, 170);
            _eventLog.HorizontalAlignment = _coverage.HorizontalAlignment = HorizontalAlignment.Center;
        }
        else if (_hudProfile.PlainSurfaces)
        {
            RestoreEventLogStyle();
            OverlayRect(_eventLog, .5f, 0, .5f, 0, -164, 8, 164, 50);
            OverlayRect(_coverage, .5f, 0, .5f, 0, -164, 52, 164, 88);
            _eventLog.HorizontalAlignment = _coverage.HorizontalAlignment = HorizontalAlignment.Center;
        }
        else
        {
            RestoreEventLogStyle();
            OverlayRect(_eventLog, 0, 0, 0, 0, 28, 104, 324, 148);
            OverlayRect(_coverage, 0, 0, 0, 0, 28, 152, 324, 190);
            _eventLog.HorizontalAlignment = _coverage.HorizontalAlignment = HorizontalAlignment.Left;
        }
    }

    private void PositionPixelCoverage()
    {
        if (!_hudProfile.PartyAlignedReceipts || _coverage is null)
            return;
        // The bundled font and wrapped line count own the final label height.
        var receipt = _eventLog.GetRect();
        var top = receipt.End.Y + 4;
        OverlayRect(_coverage, 0, 0, 0, 0, receipt.Position.X, top, receipt.End.X, top + 24);
    }

    private void RestoreEventLogStyle()
    {
        _eventLog.RemoveThemeStyleboxOverride("normal");
        _eventLog.AddThemeColorOverride("font_color", TacticalHudStyle.Muted);
        _eventLog.VerticalAlignment = VerticalAlignment.Top;
    }

    private static void OverlayRect(Control control, float left, float top, float right, float bottom, float x1, float y1, float x2, float y2)
    {
        control.AnchorLeft = left;
        control.AnchorTop = top;
        control.AnchorRight = right;
        control.AnchorBottom = bottom;
        control.OffsetLeft = x1;
        control.OffsetTop = y1;
        control.OffsetRight = x2;
        control.OffsetBottom = y2;
    }

    private void ResizeHud()
    {
        if (_hud is not null)
            _hud.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        ConfigureFeedbackLayout();
    }

    private void ResizeCamera()
    {
        // Hidden preparation has not committed its host window size yet.
        if (!_built || _camera is null || (!_camera.HasViewport && !IsVisibleInTree()))
            return;
        // The world uses the full native viewport; HUD controls intercept only their painted surfaces.
        _camera.Resize(new(_mapArea.Size.X, _mapArea.Size.Y), new(16, 110, 16, 134));
        ApplyCamera();
    }

    private void ApplyCamera()
    {
        if (_camera is null || !_camera.HasViewport)
            return;
        _miniature?.SyncCamera(_camera, _mapArea.Size);
        if (_landscapeBackdrop.Visible)
        {
            // A distant scene follows the same camera at a much shallower rate.
            // Overscan keeps the edge outside the viewport throughout a pan.
            var margin = Math.Max(64f, Math.Min(Size.X, Size.Y) * .12f);
            var size = _board.FieldSize;
            var center = _camera.Position;
            var shift = new Vector2((float)(.5 - center.X / Math.Max(1, size.X)),
                (float)(.5 - center.Y / Math.Max(1, size.Y))) * margin * 1.4f;
            _landscapeBackdrop.OffsetLeft = -margin + shift.X;
            _landscapeBackdrop.OffsetRight = margin + shift.X;
            _landscapeBackdrop.OffsetTop = -margin + shift.Y;
            _landscapeBackdrop.OffsetBottom = margin + shift.Y;
        }
        var scale = Vector2.One * (float)_camera.Zoom;
        var position = new Vector2((float)_camera.FieldOrigin.X, (float)_camera.FieldOrigin.Y);
        if (_world.Scale == scale && _world.Position == position)
            return;
        _world.Scale = scale;
        _world.Position = position;
        // Repick stationary pointers after camera changes, but a held gesture owns
        // hover suppression while capture is active.
        if (_gestures?.ActivePointerId is null && _pointerMapPosition is { } pointer)
            HoverField(ProjectMapPoint(pointer));
        PositionSplitExchange();
    }

    private void QueueZoom(double delta)
    {
        if (_bound && IsInsideTree() && !IsInputBlocked)
            _camera?.QueueZoom(delta);
    }

    private CameraPoint TrackPointer(CameraPoint point)
    {
        _pointerMapPosition = point;
        return point;
    }

    private void MapInput(InputEvent input) => MapInput(input, null);

    private void MapInput(InputEvent input, CameraPoint? capturedMapPosition)
    {
        if (!_bound || !IsInsideTree() || _gestures is null || _camera is null)
            return;
        if (HasVisibleWindow)
            return;
        if (input is InputEventMouse mousePosition)
        {
            _pointerBoundaryGeneration++;
            TrackPointer(capturedMapPosition ?? new(mousePosition.Position.X, mousePosition.Position.Y));
        }
        else if (input is InputEventPanGesture panPosition)
            TrackPointer(new(panPosition.Position.X, panPosition.Position.Y));
        else if (input is InputEventScreenTouch or InputEventScreenDrag)
            _pointerMapPosition = null;
        if (IsInputBlocked)
        {
            // Inspection/cursor projection remains read-only while actions settle.
            if (input is InputEventMouseMotion hover)
                HoverField(ProjectMapPoint(new(hover.Position.X, hover.Position.Y)));
            return;
        }
        switch (input)
        {
            case InputEventMouseButton mouse:
                if (mouse.ButtonIndex is MouseButton.WheelUp or MouseButton.WheelDown or MouseButton.WheelLeft or MouseButton.WheelRight)
                {
                    if (!mouse.Pressed)
                        return;
                    var vertical = mouse.ButtonIndex is MouseButton.WheelUp or MouseButton.WheelDown;
                    var sign = mouse.ButtonIndex is MouseButton.WheelUp or MouseButton.WheelLeft ? -1 : 1;
                    if (!_gestures.Wheel(vertical ? sign : 0, mouse.CtrlPressed, mouse.MetaPressed))
                    {
                        // Browser wheel distance is platform-defined; native discrete notches use one logical tile in screen pixels.
                        var amount = sign * 32 * (mouse.Factor == 0 ? 1 : mouse.Factor);
                        _camera.Pan(vertical ? new(0, -amount) : new(-amount, 0));
                        ApplyCamera();
                    }
                    AcceptEvent();
                    return;
                }
                if (SourceButton(mouse.ButtonIndex) is not { } button)
                    return;
                if (mouse.Canceled)
                    _gestures.Cancel(0);
                else if (mouse.Pressed)
                    _gestures.PointerDown(0, button, new(mouse.Position.X, mouse.Position.Y));
                else
                    _gestures.PointerUp(0, button, new(mouse.Position.X, mouse.Position.Y));
                AcceptEvent();
                break;
            case InputEventMouseMotion motion:
                _gestures.PointerMove(0, new(motion.Position.X, motion.Position.Y));
                break;
            case InputEventScreenTouch touch:
                if (touch.Canceled)
                    _gestures.Cancel(touch.Index + 1);
                else if (touch.Pressed)
                    _gestures.PointerDown(touch.Index + 1, 0, new(touch.Position.X, touch.Position.Y), touch.Index == 0);
                else
                    _gestures.PointerUp(touch.Index + 1, 0, new(touch.Position.X, touch.Position.Y));
                AcceptEvent();
                break;
            case InputEventScreenDrag drag:
                _gestures.PointerMove(drag.Index + 1, new(drag.Position.X, drag.Position.Y));
                AcceptEvent();
                break;
            case InputEventPanGesture pan:
                if (!_gestures.Wheel(pan.Delta.Y, pan.CtrlPressed, pan.MetaPressed))
                {
                    _camera.Pan(new(-pan.Delta.X, -pan.Delta.Y));
                    ApplyCamera();
                }
                AcceptEvent();
                break;
        }
    }

    private CameraPoint? ProjectMapPoint(CameraPoint point)
    {
        if (_camera?.HasViewport != true || point.X < 0 || point.Y < 0
            || point.X >= _mapArea.Size.X || point.Y >= _mapArea.Size.Y)
            return null;
        if (_miniature is not null)
            return point;
        // ApplyCamera commits the camera to a float canvas transform. Invert
        // that exact transform: redoing the division in double can pick the
        // adjacent opaque sprite pixel on a narrow strip of exposed terrain.
        var field = _world.Transform.AffineInverse() * new Vector2((float)point.X, (float)point.Y);
        return new CameraPoint(field.X, field.Y);
    }

    private void PressField(CameraPoint point, int button)
    {
        if (IsInputBlocked || !_bound || !IsInsideTree() || _state is null)
            return;
        if (PickPresentedField(point) is not { } picked)
            return;
        if (_tactical is null || !Current(_tactical.Stamp) || !_tactical.InteractiveCells.Contains(picked.Cell))
            return;
        _tactical.Hover(_tactical.Stamp, picked);
        if (button == 0)
            SelectHit(picked);
        else if (button == 2)
        {
            HandleTactical(_tactical.Back(_tactical.Stamp));
        }
    }

    private CameraPoint ViewportToMap(Vector2 point)
    {
        var local = _mapArea.GetGlobalTransformWithCanvas().AffineInverse() * point;
        return new(local.X, local.Y);
    }
    private CameraPoint CellCenter(CameraPoint cell)
    {
        var point = _board.Projection.CellCenter(new Empire.Core.Geometry.Coord((int)cell.X, (int)cell.Y));
        return new(point.X, point.Y);
    }
    private static int? SourceButton(MouseButton button) => button switch
    {
        MouseButton.Left => 0,
        MouseButton.Middle => 1,
        MouseButton.Right => 2,
        _ => null,
    };

    /// <summary>Explicit subject interaction entry point also used by native contract checks.</summary>
    public void SelectHit(TacticalHit hit)
    {
        if (_tactical is null || !Current(_tactical.Stamp))
            return;
        if (GetViewport().GuiGetFocusOwner() is Button focused && IsAncestorOf(focused))
            focused.ReleaseFocus();
        HandleTactical(_tactical.Click(_tactical.Stamp, hit));
    }

    private void UpdateHeader()
    {
        if (_state is null)
            return;
        var over = _state["phase"]!.GetValue<string>() == "over";
        _turn.Text = over ? _text.Format("battle.header.finished") : _text.Format("battle.header.turn",
            _state["turn"]!.GetValue<int>(), _battleText.PlayerName(_state["levelId"]!.GetValue<string>(), _state["currentPlayer"]!.GetValue<int>()));
        if (over)
            ShowFeedback(_battleText.DescribeConclusion(EcmaJson.ToElement(_state)));
    }

    // Tactical intent integration lives in BattleScreen.Tactical.cs.

    private static Label Text(string text, int size, Color color)
    {
        var label = new Label { Text = text };
        label.AddThemeFontSizeOverride("font_size", size);
        label.AddThemeColorOverride("font_color", color);
        return label;
    }
    private static Label Wrapped(string text) => new()
    {
        Text = text,
        AutowrapMode = TextServer.AutowrapMode.WordSmart,
        SizeFlagsHorizontal = SizeFlags.ExpandFill
    };
    private static Button Button(string text, Action action)
    {
        var button = new Button
        {
            Text = text,
            CustomMinimumSize = new Vector2(0, 38),
            AutowrapMode = TextServer.AutowrapMode.WordSmart
        };
        button.Pressed += action;
        return button;
    }
    private static void Clear(Node node)
    {
        foreach (var child in node.GetChildren())
        {
            node.RemoveChild(child);
            child.QueueFree();
        }
    }
}
