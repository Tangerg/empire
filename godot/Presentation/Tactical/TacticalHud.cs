#nullable enable
using System;
using System.Linq;
using System.Collections.Generic;
using Godot;

namespace Empire.Presentation.Tactical;

/// <summary>Native, keyboard-focusable controls over revision-bound immutable rows.</summary>
public partial class TacticalHud : Control
{
    private static readonly Vector2I DossierSize = new(360, 420);
    private TacticalHudProjection? current;
    private long generation;
    private bool submitted;
    private Button? pendingOrder;
    private TacticalHudArt? art;
    private Color Accent => presentation.PixelChrome ? new Color("#ffda82") : presentation.PlainSurfaces ? new Color("#ffe0a0") : TacticalHudStyle.Gold;
    private Color MutedInk => presentation.PixelChrome ? new Color("#c1c4ae") : presentation.PlainSurfaces ? new Color("#b8d6c4") : TacticalHudStyle.Muted;
    private TacticalHudPresentation presentation = TacticalHudPresentation.Default;
    private Callable? pendingDuelLayout;
    private Vector2? duelFocus;
    private IReadOnlyList<Vector2> duelFeet = [];
    internal bool UsesSplitExchange => presentation.SplitExchange;

    internal void PositionSplitExchange(Vector2? point, IReadOnlyList<Vector2> feet)
    {
        if (!UsesSplitExchange)
            return;
        duelFocus = point;
        duelFeet = feet;
        QueueDuelLayout();
    }

    private void QueueDuelLayout()
    {
        if (pendingDuelLayout.HasValue || !IsInsideTree() || DisplayServer.GetName() == "headless")
            return;
        var callback = Callable.From(() =>
        {
            pendingDuelLayout = null;
            if (IsInsideTree()) PlaceDuelExchange();
        });
        pendingDuelLayout = callback;
        RenderingServer.Singleton.Connect(RenderingServer.SignalName.FramePreDraw, callback, (uint)ConnectFlags.OneShot);
    }

    private void PlaceDuelExchange()
    {
        var card = GetNodeOrNull<Control>("forecastPlate");
        if (card?.FindChild("DuelExchangeSlot", true, false) is not Control slot ||
            slot.GetNodeOrNull<Control>("Exchange") is not { } pair ||
            pair.GetNodeOrNull<Control>("attacker") is not { } left ||
            pair.GetNodeOrNull<Control>("recipient") is not { } right)
            return;

        var restingOrigin = slot.GetGlobalRect().Position;
        var restingLeft = new Rect2(restingOrigin + left.Position, left.Size);
        var restingRight = new Rect2(restingOrigin + right.Position, right.Size);
        if (duelFocus is not { } focus || restingLeft.Size.Y <= 0 || restingRight.Size.Y <= 0)
            return;

        // Only the readouts move. Reserve the lower row in the layout, so
        // Cancel/Confirm do not jump and keep their existing focus order.
        var subject = new Rect2(focus - new Vector2(58, 110), new Vector2(116, 146));
        if (!restingLeft.Intersects(subject) && !restingRight.Intersects(subject))
        {
            pair.Position = Vector2.Zero;
            return;
        }
        var firstRowY = Math.Min(restingLeft.Position.Y, restingRight.Position.Y);
        var lastRowY = Math.Max(restingLeft.End.Y, restingRight.End.Y);
        var available = new[] { 96f, 164f, 236f, 310f, subject.Position.Y - (lastRowY - firstRowY) - 16 };
        var offset = available.Where(top => top >= 92 && top < firstRowY)
            .Select(top => new Vector2(0, top - firstRowY))
            .Where(shift => !Move(restingLeft, shift).Intersects(subject) && !Move(restingRight, shift).Intersects(subject))
            .OrderBy(shift => duelFeet.Sum(foot =>
            {
                var silhouette = new Rect2(foot - new Vector2(44, 92), new Vector2(88, 108));
                return Move(restingLeft, shift).Intersection(silhouette).Area
                     + Move(restingRight, shift).Intersection(silhouette).Area;
            }))
            .ThenBy(shift => Math.Abs(shift.Y))
            .Select(shift => (Vector2?)shift).FirstOrDefault();
        pair.Position = offset ?? Vector2.Zero;

        static Rect2 Move(Rect2 box, Vector2 shift) => new(box.Position + shift, box.Size);
    }

    private Font? numericFont;
    public void ConfigurePresentation(TacticalHudPresentation value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (presentation == value)
            return;
        presentation = value;
        numericFont = value.NumericFontPath is { } path
            ? new FontVariation
            {
                BaseFont = GD.Load<Font>(path) ?? throw new InvalidOperationException("Missing field counter font."),
                OpentypeFeatures = new Godot.Collections.Dictionary { [TextServerManager.GetPrimaryInterface().NameToTag("tnum")] = 1 }
            }
            : null;
        TextureFilter = value.NativeHud ? TextureFilterEnum.Linear : TextureFilterEnum.ParentNode;
        Theme = value.PlainSurfaces ? TacticalHudStyle.CreatePlain(value) : TacticalHudStyle.Create();
        detailPopup?.AddThemeStyleboxOverride("panel", DossierSurface());
        pendingOrder = null;
        current = null;
        if (value.PortraitStage || value.CompactHeaders && !value.PixelChrome)
            expanded.Remove("objectives");
        else
            expanded.Add("objectives");
    }
    private ReadingScroll? detailScroll;
    private VBoxContainer? details;
    private PopupPanel? detailPopup;
    private Button? detailClose;
    private Label? detailHeading;
    private string? detailOpenerName;
    private TacticalStamp? detailOpeningStamp;
    private readonly HashSet<string> expanded = new() { "objectives" };
    public void ConfigureArt(TacticalHudArt value)
    {
        if (ReferenceEquals(art, value))
            return;
        pendingOrder = null;
        ReleaseTextureReferences(this);
        art = value;
        current = null;
    }
    private static void ReleaseTextureReferences(Node node)
    {
        if (node is TextureRect texture)
            texture.Texture = null;
        if (node is Button button)
            button.Icon = null;
        foreach (var child in node.GetChildren())
            ReleaseTextureReferences(child);
    }
    public override void _ExitTree()
    {
        if (pendingDuelLayout is { } callback)
        {
            RenderingServer.Singleton.Disconnect(RenderingServer.SignalName.FramePreDraw, callback);
            pendingDuelLayout = null;
        }
        generation++;
        pendingOrder = null;
        current = null;
        ReleaseTextureReferences(this);
    }
    public event Action<TacticalHudIntent>? IntentRequested;
    public TacticalHudProjection? Projection => current;

    internal TacticalHudIntent? FocusedBackIntent(Button button)
    {
        if (current is not { Busy: false } projection || button.Disabled || button.IsQueuedForDeletion()
            || !button.IsVisibleInTree() || !IsAncestorOf(button))
            return null;
        var key = button.GetMeta("hud_key", "").AsString();
        foreach (var section in projection.Sections)
            foreach (var row in section.Rows)
                if (row is { Enabled: true, Intent: { Kind: TacticalHudIntentKind.Back } intent }
                    && key == section.Key + "/" + row.Key)
                    return intent;
        return null;
    }

    private bool showHint = true;
    public bool ShowHint
    {
        get => showHint;
        set
        {
            if (showHint == value)
                return;
            showHint = value;
            if (current is { } projection)
                Apply(projection, refresh: true);
        }
    }
    public event Action? DossierVisibilityChanged;
    public event Action<string>? DisclosureClosed;
    public bool IsDisclosed(string section) => expanded.Contains(section);
    public bool DossierVisible => GodotObject.IsInstanceValid(detailPopup) && detailPopup!.IsInsideTree() && detailPopup.Visible;
    public bool OwnsWindowFocus => DossierVisible && detailPopup!.HasFocus();

    public void Apply(TacticalHudProjection projection) => Apply(projection, refresh: false);

    private void Apply(TacticalHudProjection projection, bool refresh)
    {
        if (!refresh && current is { } previous && Equivalent(previous, projection))
            return;
        var oldActions = current?.Sections.FirstOrDefault(section => section.Key is "commands" or "deployment" or "recruit" or "tactics");
        var nextActions = projection.Sections.FirstOrDefault(section => section.Key is "commands" or "deployment" or "recruit" or "tactics");
        var oldMainActions = current?.Sections.FirstOrDefault(section => section.Key is "commands" or "target" or "deployment" or "recruit" or "tactics");
        var mainActions = projection.Sections.FirstOrDefault(section => section.Key is "commands" or "target" or "deployment" or "recruit" or "tactics");
        var forecast = projection.Sections.FirstOrDefault(section => section.Key == "forecast");
        var target = projection.Sections.FirstOrDefault(section => section.Key == "target");
        var inlineConfirm = presentation.InlaidChrome && forecast is not null
            && target?.Rows.Any(row => row.Key == "confirm-preview") == true;
        var showInstruction = ShowHint && projection.Hint.Length > 0 && !inlineConfirm;
        var keepForecast = presentation.InlaidChrome && forecast is not null && current is not null
            && current.Stamp == projection.Stamp && current.Busy == projection.Busy
            && current.Sections.Any(section => SameSection(section, forecast))
            && (target is null || current.Sections.Any(section => SameSection(section, target)));
        var preserveActions = current is not null && current.Stamp == projection.Stamp && current.Busy == projection.Busy
            && oldActions is not null && nextActions is not null && SameSection(oldActions, nextActions);
        // Compound forecasts still rebuild; bottom instructions also require their layout composition to match.
        // Unchanged sections must not reshape all their text on every hover.
        var retainedSections = current is not null && current.Stamp == projection.Stamp && current.Busy == projection.Busy
            ? projection.Sections.Where(section => section.Key is not ("forecast" or "target")
                && (section.Key != "unit" || current.Portrait == projection.Portrait)
                && current.Sections.Any(old => SameSection(old, section))).Select(section => section.Key).ToHashSet()
            : new HashSet<string>();
        if (keepForecast)
            retainedSections.Add("forecast");
        var nextTile = projection.Sections.FirstOrDefault(section => section.Key == "tile");
        var tileGroup = details?.GetNodeOrNull<VBoxContainer>("tile");
        var refreshTile = tileGroup is not null && current is not null && current.Stamp == projection.Stamp && current.Busy == projection.Busy
            && nextTile is not null && current.Sections.FirstOrDefault(section => section.Key == "tile") is { } oldTile
            && SameTextStructure(oldTile, nextTile);
        if (refreshTile)
            retainedSections.Add("tile");
        var oldUnitDetails = current?.Sections.FirstOrDefault(section => section.Key == "unit-details");
        var nextUnitDetails = projection.Sections.FirstOrDefault(section => section.Key == "unit-details");
        var unitDetailsGroup = details?.GetNodeOrNull<VBoxContainer>("unit-details");
        var refreshUnitDetails = unitDetailsGroup is not null && current is not null
            && current.Stamp == projection.Stamp && current.Busy == projection.Busy
            && !retainedSections.Contains("unit-details")
            && oldUnitDetails is not null && nextUnitDetails is not null
            && CanRefreshReadOnlyRows(oldUnitDetails) && CanRefreshReadOnlyRows(nextUnitDetails);
        if (refreshUnitDetails)
            retainedSections.Add("unit-details");
        var hasDossier = projection.Sections.Any(section => section.Key is "unit-details" or "site" or "structure" or "stances" or "formations" or "roster");
        var retained = preserveActions ? GetChildren().Where(child => child.Name == oldActions!.Key || child.Name == "OrderTray").ToHashSet() : new HashSet<Node>();
        foreach (var child in GetChildren())
            if (retainedSections.Contains(child.Name) || retainedSections.Any(key => child.Name == key + "Plate")
                || retainedSections.Contains("unit") && (child.Name == "PortraitTray" || child.Name == "PortraitMedallion"))
                retained.Add(child);
        if (detailPopup is not null)
            retained.Add(detailPopup);
        var previousPartyProjection = current;
        var partyStrip = GetNodeOrNull<HBoxContainer>("PartyStrip");
        var retainParty = presentation.PixelChrome && partyStrip is not null && current is not null
            && current.Stamp.Binding == projection.Stamp.Binding && SamePartyIdentity(current.Party, projection.Party);
        if (retainParty)
            retained.Add(partyStrip!);
        var fieldTerrain = projection.LandingTerrain ?? nextTile;
        if (presentation.TerrainContext && fieldTerrain is not null && retainedSections.Contains("crown")
            && GetNodeOrNull<Control>("TerrainContext") is { } terrainContext)
            retained.Add(terrainContext);
        if (hasDossier && current is not null && current.Stamp == projection.Stamp && current.Busy == projection.Busy
            && current.DossierSubject == projection.DossierSubject
            && GetNodeOrNull<Button>("DossierButton") is { } dossierEntry)
            retained.Add(dossierEntry);
        var mountedHint = GetNodeOrNull<Label>("SelectionHint") ?? GetNodeOrNull<Label>("InstructionTray/SelectionHint");
        var preserveInstruction = current is not null && current.Stamp == projection.Stamp && current.Busy == projection.Busy
            && current.Hint == projection.Hint && forecast is null && current.Sections.All(section => section.Key != "forecast")
            && mountedHint is not null && mountedHint.Visible == showInstruction
            && (oldMainActions is null && mainActions is null
                || preserveActions && ReferenceEquals(oldMainActions, oldActions) && ReferenceEquals(mainActions, nextActions));
        if (preserveInstruction)
        {
            retained.Add(mountedHint!);
            if ((mainActions is null || presentation.TranslucentFieldChrome) && GetNodeOrNull<Control>("InstructionTray") is { } instructionBacking)
                retained.Add(instructionBacking);
        }
        var focused = detailPopup?.GuiGetFocusOwner() ?? GetViewport()?.GuiGetFocusOwner();
        var sameReadingSubject = current is not null && current.Stamp.Binding == projection.Stamp.Binding
            && current.DossierSubject == projection.DossierSubject;
        var focusKey = !sameReadingSubject && focused is not null && detailScroll?.IsAncestorOf(focused) == true
            ? null : focused?.GetMeta("hud_key", "").AsString();
        var scrollPosition = sameReadingSubject ? detailScroll?.ScrollVertical ?? 0 : 0;
        var preserveVisibleFocus = sameReadingSubject && focused is not null && detailScroll is not null
            && detailScroll.IsAncestorOf(focused) && detailScroll.GetGlobalRect().Encloses(focused.GetGlobalRect());
        if (refreshUnitDetails)
            RefreshUnitDetails(unitDetailsGroup!, oldUnitDetails!, nextUnitDetails!);
        current = projection;
        var renderedGeneration = ++generation;
        if (refreshTile)
            RefreshTileText(tileGroup!, nextTile!);
        if (!refresh)
            submitted = false;
        foreach (var child in GetChildren())
        {
            if (retained.Contains(child))
                continue;
            ReleaseTextureReferences(child);
            RemoveChild(child);
            child.QueueFree();
        }
        MouseFilter = MouseFilterEnum.Ignore;
        if (presentation.PixelChrome)
        {
            if (retainParty) RefreshPartyStrip(partyStrip!, projection, previousPartyProjection);
            else MountPartyStrip(projection, focusKey);
        }
        if (detailPopup is null)
        {
            detailPopup = new PopupPanel { Name = "UnitDossier", MinSize = DossierSize, WrapControls = false };
            detailPopup.AddThemeStyleboxOverride("panel", DossierSurface());
            AddChild(detailPopup);
            detailPopup.VisibilityChanged += () => DossierVisibilityChanged?.Invoke();
            var body = new VBoxContainer { Name = "DossierBody" };
            body.AddThemeConstantOverride("separation", 8);
            detailPopup.AddChild(body);
            var header = new HBoxContainer { Name = "DossierHeader" };
            header.AddThemeConstantOverride("separation", 8);
            body.AddChild(header);
            detailHeading = new Label
            {
                Name = "DossierHeading",
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
                MouseFilter = MouseFilterEnum.Pass
            };
            detailHeading.AddThemeFontSizeOverride("font_size", 18);
            detailHeading.AddThemeColorOverride("font_color", TacticalHudStyle.Ink);
            header.AddChild(detailHeading);
            detailClose = new Button { Name = "DossierClose", Text = projection.CloseLabel, SizeFlagsHorizontal = SizeFlags.ShrinkEnd };
            CompactButton(detailClose);
            detailClose.Pressed += () => detailPopup.Hide();
            header.AddChild(detailClose);
            detailPopup.PopupHide += () =>
            {
                var openerName = detailOpenerName;
                var openingStamp = detailOpeningStamp;
                var closingGeneration = generation;
                detailOpenerName = null;
                detailOpeningStamp = null;
                Callable.From(() =>
                {
                    if (GodotObject.IsInstanceValid(this) && IsInsideTree() && generation == closingGeneration && !DossierVisible
                        && current is { } live && openingStamp is { } opened && live.Stamp.Binding == opened.Binding
                        && live.Stamp.Revision >= opened.Revision
                        && openerName is not null && FindChild(openerName, true, false) is Button opener && opener.IsVisibleInTree())
                        opener.GrabFocus();
                }).CallDeferred();
            };
            detailScroll = new ReadingScroll
            {
                Name = "DetailScroll",
                FollowFocus = true,
                HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
                CustomMinimumSize = new Vector2(328, 0),
                SizeFlagsVertical = SizeFlags.ExpandFill
            };
            body.AddChild(detailScroll);
            details = new VBoxContainer { Name = "Details", SizeFlagsHorizontal = SizeFlags.ExpandFill };
            details.AddThemeConstantOverride("separation", 10);
            detailScroll.AddChild(details);
            body.AddChild(detailScroll.CreateReadingHint(projection.ReadingHint));
        }
        detailClose!.Text = projection.CloseLabel;
        detailHeading!.Text = projection.Sections.FirstOrDefault(section => section.Key == "unit")?.Title
            ?? DossierSection(projection)?.Title ?? "";
        detailHeading.TooltipText = detailHeading.Text;
        detailScroll!.SetReadingHint(projection.ReadingHint);
        foreach (var child in details!.GetChildren())
        {
            if (retainedSections.Contains(child.Name))
                continue;
            ReleaseTextureReferences(child);
            details.RemoveChild(child);
            child.QueueFree();
        }
        void WireDossier(Button button, string? expandedKey = null)
        {
            var popup = detailPopup;
            button.Pressed += () =>
            {
                if (current is null || !IsInsideTree() || !button.IsInsideTree())
                    return;
                // A map-hover refresh may remove ancillary terrain while this native click
                // is pending. Bind the read request to its subject, not every render.
                var openingSubject = current.DossierSubject;
                var openingStamp = current.Stamp;
                Callable.From(() =>
                {
                    if (!GodotObject.IsInstanceValid(this) || !IsInsideTree() || IsQueuedForDeletion()
                        || current?.Stamp != openingStamp || current.DossierSubject != openingSubject
                        || !GodotObject.IsInstanceValid(button) || button.IsQueuedForDeletion() || !button.IsInsideTree() || !IsAncestorOf(button)
                        || !GodotObject.IsInstanceValid(popup) || popup.IsQueuedForDeletion() || !popup.IsInsideTree() || popup.Visible)
                        return;
                    var readingKey = expandedKey ?? DossierSection(current)?.Key;
                    if (readingKey is not null && details.GetNodeOrNull<VBoxContainer>(readingKey) is { } section
                        && section.GetChildren().OfType<Button>().SingleOrDefault(button =>
                            button.GetMeta("hud_key", "").AsString() == readingKey + "/disclosure") is { } disclosure)
                    {
                        if (expandedKey is not null || !disclosure.ButtonPressed)
                            detailScroll!.ScrollVertical = 0;
                        disclosure.ButtonPressed = true;
                    }
                    detailOpenerName = button.Name;
                    detailOpeningStamp = openingStamp;
                    // The window owns the reading viewport; wrapped text and disclosures
                    // consume its available space instead of resizing it outside the screen.
                    popup.PopupCentered(DossierSize);
                    detailClose!.GrabFocus();
                }).CallDeferred();
            };
        }
        var composed = presentation.PortraitStage;
        var portraitRight = UsesSplitExchange ? 446 : composed ? 398 : presentation.PixelChrome ? 268 : presentation.PlainSurfaces ? 232 : 274;
        var orderLeft = UsesSplitExchange ? 486 : composed ? 422 : portraitRight + 4;
        var actionFloor = composed ? -92 : -8;
        var orderContentLeft = orderLeft + (composed ? 8 : 14);
        var unitTextLeft = UsesSplitExchange ? 236 : composed ? 219 : presentation.PixelChrome ? 132 : presentation.PlainSurfaces ? 100 : 120;
        if (!retainedSections.Contains("unit") && projection.Sections.Any(section => section.Key == "unit"))
        {
            var portraitTray = TacticalHudStyle.CommandTray(presentation);
            portraitTray.Name = "PortraitTray";
            AddChild(portraitTray);
            if (composed)
                Place(portraitTray, 0, 1, 0, 1, UsesSplitExchange ? 151 : 174,
                    -158, portraitRight, -20);
            else
                Place(portraitTray, 0, 1, 0, 1, 14, presentation.InlaidChrome ? -156 : presentation.PixelChrome ? -152 : -126, portraitRight, -8);
        }
        var actionCount = mainActions?.Key == "target" ? forecast is null ? 2 : 0 : mainActions?.Rows.Count(row => row.Key != "cancel") ?? 0;
        const int maximumActionSlots = 4;
        var actionSlots = Math.Max(2, Math.Min(maximumActionSlots, actionCount));
        if (actionCount > 0 && !preserveActions)
        {
            var actionTray = TacticalHudStyle.CommandTray(presentation);
            actionTray.Name = "OrderTray";
            AddChild(actionTray);
            Place(actionTray, 0, 1, 0, 1, orderLeft, actionFloor - (composed ? 106 : 118), orderLeft + actionSlots * 106 + 28, actionFloor);
        }
        foreach (var section in projection.Sections.OrderBy(section => Priority(section.Key)))
        {
            if (retainedSections.Contains(section.Key))
                continue;
            if (section.Key == "target" && forecast is not null)
                continue;
            var group = new VBoxContainer { Name = section.Key, SizeFlagsHorizontal = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Ignore };
            var recoveryForecast = composed && section.Key == "forecast" && section.Rows.Any(row => row.Key == "heal-preview" && row.Impact is not null);
            var fieldCard = presentation.InlaidChrome && section.Key == "objectives";
            group.AddThemeConstantOverride("separation", fieldCard ? 1 : section.Key is "crown" or "unit" ? 2 : 5);
            if (section.Key == "crown")
                MountPlate(group, false, 0, 0, 0, 0, 14, 8, presentation.CompactHeaders ? 250 : 350, presentation.CompactHeaders ? 80 : 108);
            else if (section.Key == "objectives")
            {
                if (presentation.PlainSurfaces)
                    MountPlate(group, true, 1, 0, 1, 0, -254, 58, -14, 146);
                else
                    MountPlate(group, true, 1, 0, 1, 0, -326, 58, -14, presentation.CompactHeaders ? 130 : 160);
            }
            else if (section.Key == "unit")
            {
                AddChild(group);
                Place(group, 0, 1, 0, 1, unitTextLeft, composed ? -150 : presentation.PixelChrome ? -142 : -118,
                    portraitRight - 10, composed ? -50 : -35);
            }
            else if (section.Key == "forecast")
            {
                if (composed)
                {
                    var forecastWidth = UsesSplitExchange ? recoveryForecast ? 430f : 1050f
                        : recoveryForecast ? 352f : 510f;
                    var forecastLeft = (Size.X - forecastWidth) * .5f;
                    var forecastTop = UsesSplitExchange ? actionFloor - 152 : actionFloor - 122;
                    MountPlate(group, false, 0, 1, 0, 1, forecastLeft, forecastTop, forecastLeft + forecastWidth, actionFloor);
                }
                else
                    MountPlate(group, false, 0, 1, 0, 1, orderLeft, -126, orderLeft + (presentation.InlaidChrome ? 472 : 388), -8);
            }
            else if (section == mainActions)
            {
                AddChild(group);
                Place(group, 0, 1, 0, 1, orderContentLeft, actionFloor - (composed ? 101 : 105),
                    orderContentLeft + actionSlots * 106, actionFloor - (composed ? 11 : 27));
            }
            else
                details.AddChild(group);
            var header = new HBoxContainer { Name = "Heading", SizeFlagsHorizontal = SizeFlags.ExpandFill };
            var heading = Label(section.Title, section.Key == "unit" && composed ? 29
                : section.Key == "crown" && presentation.CompactHeaders ? 17 : section.Key is "crown" or "unit" ? 19 : 13,
                section.Key == "objectives" ? presentation.CompactHeaders ? Accent : new Color("#453921") : section.Key is "crown" or "unit" or "forecast" or "commands" ? Accent : MutedInk);
            header.AddChild(heading);
            group.AddChild(header);
            var collapsible = section.Key is "objectives" or "forecast-details" or "unit-details" or "roster" or "tile" or "stances" or "formations" or "careers";
            VBoxContainer rows = group;
            Control? attachedOptionalInstruction = null;
            if (collapsible)
            {
                header.Visible = false;
                var summary = section.Key == "objectives" ? section.Rows.FirstOrDefault(row => row.Hint.Length > 0 && row.Intent is null) : null;
                var title = DisclosureTitle(section);
                if (section.Key == "objectives" && presentation.PlainSurfaces && summary is not null)
                {
                    var goal = Label(summary.Hint, 14, Accent);
                    goal.Name = "PrimaryObjectiveSummary";
                    goal.AutowrapMode = TextServer.AutowrapMode.WordSmart;
                    goal.TooltipText = summary.Hint;
                    group.AddChild(goal);
                    if (presentation.PixelChrome && summary.Gauge is { Maximum: > 0 } gauge)
                    {
                        var meter = new ProgressBar
                        {
                            Name = "ObjectiveProgress",
                            MaxValue = gauge.Maximum,
                            Value = gauge.Value,
                            ShowPercentage = false,
                            MouseFilter = MouseFilterEnum.Ignore,
                            CustomMinimumSize = new Vector2(0, fieldCard ? 4 : 7)
                        };
                        meter.AddThemeStyleboxOverride("background", TacticalHudStyle.PixelPanel("#201c17", 0, "#69573d"));
                        meter.AddThemeStyleboxOverride("fill", TacticalHudStyle.PixelPanel("#e6b54b", 0, "#f4ce75"));
                        group.AddChild(meter);
                    }
                }
                var toggle = new Button
                {
                    Text = (expanded.Contains(section.Key) ? "−  " : "+  ") + title,
                    TooltipText = summary?.Hint ?? "",
                    Alignment = HorizontalAlignment.Left,
                    AutowrapMode = presentation.CompactHeaders && section.Key == "objectives" ? TextServer.AutowrapMode.WordSmart : TextServer.AutowrapMode.Off,
                    ToggleMode = true,
                    ButtonPressed = expanded.Contains(section.Key)
                };
                CompactButton(toggle);
                if (fieldCard)
                {
                    toggle.CustomMinimumSize = new Vector2(0, presentation.TranslucentFieldChrome ? 25 : 22);
                    toggle.AddThemeFontSizeOverride("font_size", presentation.TranslucentFieldChrome ? 14 : 12);
                    toggle.AddThemeColorOverride("font_color", new Color("#ede1b8"));
                    foreach (var face in new[] { "normal", "pressed", "hover", "hover_pressed" })
                        toggle.AddThemeStyleboxOverride(face, TacticalHudStyle.Panel(
                            face.StartsWith("hover", StringComparison.Ordinal) ? "#455567"
                                : presentation.TranslucentFieldChrome ? "#1b293a61" : "#1b293a", 1, "#00000000"));
                }
                if (section.Key == "objectives" && !presentation.CompactHeaders)
                {
                    TacticalHudStyle.PaperButton(toggle);
                }
                toggle.SetMeta("hud_key", section.Key + "/disclosure");
                group.AddChild(toggle);
                RestoreFocus(toggle, section.Key + "/disclosure");
                rows = new VBoxContainer { Name = "Content", Visible = expanded.Contains(section.Key), SizeFlagsHorizontal = SizeFlags.ExpandFill };
                rows.AddThemeConstantOverride("separation", fieldCard ? 2 : 4);
                group.AddChild(rows);
                var content = rows;
                toggle.Toggled += open =>
                {
                    if (current is null || !IsInsideTree() || !toggle.IsInsideTree())
                        return;
                    if (open)
                        expanded.Add(section.Key);
                    else
                        expanded.Remove(section.Key);
                    content.Visible = open;
                    if (attachedOptionalInstruction is not null)
                        attachedOptionalInstruction.Visible = open;
                    var liveSection = current.Sections.Single(value => value.Key == section.Key);
                    toggle.Text = (open ? "−  " : "+  ") + DisclosureTitle(liveSection);
                    if (!open)
                        DisclosureClosed?.Invoke(section.Key);
                };
            }
            if (section.Key == "forecast")
            {
                if (projection.Sections.FirstOrDefault(value => value.Key == "forecast-details") is { } calculation)
                {
                    var detail = new Button { Name = "ForecastDetailsButton", Text = calculation.Title };
                    CompactButton(detail);
                    header.AddChild(detail);
                    WireDossier(detail, "forecast-details");
                }
                if (!presentation.InlaidChrome && target is not null)
                    foreach (var row in target.Rows.Where(row => row.Key != "confirm-preview"))
                        header.AddChild(Order(row, target.Key, compact: true));
            }
            if (section.Key == "target")
            {
                foreach (var row in section.Rows.Where(row => row.Key != "confirm-preview"))
                    header.AddChild(Order(row, section.Key, compact: true));
                continue;
            }
            if (section.Key == "unit")
            {
                if (projection.Portrait is { } portrait && art is not null)
                {
                    var portraitPlate = new PanelContainer { Name = "PortraitMedallion", MouseFilter = UsesSplitExchange ? MouseFilterEnum.Ignore : MouseFilterEnum.Stop };
                    var rim = presentation.TranslucentFieldChrome ? TacticalHudStyle.FieldVeil("#17242b9e", 0)
                        : presentation.InlaidChrome ? TacticalHudStyle.PixelPanel("#192a40", 3, "#caa879") : presentation.PixelChrome ? TacticalHudStyle.PixelPanel("#242a27", 3, "#a89a7e") : presentation.PlainSurfaces
                        ? TacticalHudStyle.Panel("#293e36", 3, "#c8ae74")
                        : TacticalHudStyle.Panel("#37382b", 3, "#b29862");
                    if (!presentation.PixelChrome)
                        rim.CornerRadiusTopLeft = rim.CornerRadiusTopRight = rim.CornerRadiusBottomLeft = rim.CornerRadiusBottomRight = 36;
                    if (!presentation.TranslucentFieldChrome)
                        rim.BorderWidthLeft = rim.BorderWidthRight = rim.BorderWidthTop = rim.BorderWidthBottom = 2;
                    portraitPlate.AddThemeStyleboxOverride("panel", composed ? new StyleBoxEmpty() : rim);
                    AddChild(portraitPlate);
                    var portraitSize = UsesSplitExchange ? 218 : composed ? 202 : presentation.PixelChrome ? 100 : presentation.PlainSurfaces ? 68 : 80;
                    var portraitBottom = UsesSplitExchange ? -19 : composed ? -14 : presentation.InlaidChrome ? -46 : presentation.PixelChrome ? -43 : -64;
                    var portraitLeft = composed ? 10 : presentation.PixelChrome ? 22 : 28;
                    Place(portraitPlate, 0, 1, 0, 1, portraitLeft, portraitBottom - portraitSize, portraitLeft + portraitSize, portraitBottom);
                    portraitPlate.AddChild(new TextureRect
                    {
                        Name = "InspectedPortrait",
                        Texture = art.Portrait(portrait),
                        MouseFilter = MouseFilterEnum.Ignore,
                        Material = composed ? new ShaderMaterial
                        {
                            Shader = GD.Load<Shader>("res://assets/ruins-c01/hud_portrait_fade.gdshader")
                        } : null,
                        TextureFilter = presentation.PixelChrome ? TextureFilterEnum.LinearWithMipmaps : TextureFilterEnum.Linear,
                        ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                        StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                        CustomMinimumSize = Vector2.One * (portraitSize - 6)
                    });
                }
                rows = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
                rows.AddThemeConstantOverride("separation", 2);
                group.AddChild(rows);
                var identity = section.Rows.FirstOrDefault(row => row.Key == "selection");
                if (identity is not null)
                {
                    var state = Label(identity.Label, 12, MutedInk);
                    state.TooltipText = identity.Hint;
                    state.AutowrapMode = TextServer.AutowrapMode.Off;
                    rows.AddChild(state);
                }
            }
            var pairedForecast = section.Key == "forecast" && section.Rows.Any(row => row.Key == "attacker");
            if (pairedForecast)
                group.TooltipText = string.Join("\n", section.Rows.Select(row => row.Label)) + "\n" + projection.Hint;
            if (recoveryForecast)
                MountRecovery(group, section);
            else if (pairedForecast && presentation.InlaidChrome)
                MountExchange(group, section);
            else if (pairedForecast)
            {
                var pair = new HBoxContainer { Name = "Exchange", SizeFlagsHorizontal = SizeFlags.ExpandFill };
                pair.AddThemeConstantOverride("separation", 12);
                group.AddChild(pair);
                foreach (var (identity, damage) in new[] { ("attacker", "counter"), ("recipient", "strike") })
                {
                    var column = new VBoxContainer { Name = identity, SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsStretchRatio = 1 };
                    column.AddThemeConstantOverride("separation", 4);
                    pair.AddChild(column);
                    AddReadOnly(column, section.Rows.Single(row => row.Key == identity), 13);
                    AddReadOnly(column, section.Rows.Single(row => row.Key == damage), 12);
                }
            }
            if (pairedForecast)
            {
                var effects = new GridContainer { Name = "ForecastEffects", Columns = 2, SizeFlagsHorizontal = SizeFlags.ExpandFill };
                effects.AddThemeConstantOverride("h_separation", 12);
                effects.AddThemeConstantOverride("v_separation", 3);
                foreach (var row in section.Rows.Where(row => row.Key is not ("attacker" or "recipient" or "strike" or "counter" or "forecast-scope")
                    && !row.Key.StartsWith("hit-effect-", StringComparison.Ordinal)))
                {
                    var effect = Label(row.Label, 12, row.Key is "recipient-dies" or "attacker-dies" ? new Color("#e5a08b") : Accent);
                    effect.Name = row.Key;
                    effect.TooltipText = row.Hint;
                    effects.AddChild(effect);
                }
                if (effects.GetChildCount() > 0)
                    group.AddChild(effects);
                else
                    effects.Free();
            }
            GridContainer? commandGrid = null;
            if (section == mainActions && section.Key != "target")
            {
                commandGrid = new GridContainer { Name = "Orders", Columns = Math.Max(1, Math.Min(maximumActionSlots, section.Rows.Count(row => row.Key != "cancel"))), SizeFlagsHorizontal = SizeFlags.ShrinkBegin };
                if (presentation.PixelChrome) { commandGrid.AddThemeConstantOverride("h_separation", 5); commandGrid.AddThemeConstantOverride("v_separation", 4); }
                rows.AddChild(commandGrid);
            }
            foreach (var row in section.Rows)
            {
                if (pairedForecast || recoveryForecast || row.Key == "confirm-preview"
                    || section.Key == "forecast" && (row.Key == "forecast-scope" || row.Key.StartsWith("hit-effect-", StringComparison.Ordinal)))
                    continue;
                if (section.Key == "unit" && row.Key is "selection" or "owner")
                    continue;
                if (section.Key == "objectives" && row.Hint.Length > 0 && row.Intent is null)
                    continue;
                var actionableObjective = composed && !row.DisclosedOnly && (row.Intent?.Kind == TacticalHudIntentKind.FocusObjective
                    || row.Key.StartsWith("scenario-hint:", StringComparison.Ordinal) && !row.Key.EndsWith(":instruction", StringComparison.Ordinal));
                // The disclosed ferry guidance belongs to its existing
                // optional locator, not to the required objectives above it.
                var attachment = UsesSplitExchange && section.Key == "objectives"
                    && row.Key == "scenario-hint:light-ferry:instruction";
                var rowParent = section.Key == "objectives" && (attachment || actionableObjective || presentation.CompactHeaders
                    && row.Key.StartsWith("failure:", StringComparison.Ordinal)) ? group : rows;
                if (row.Intent is not null)
                {
                    var button = Order(row, section.Key, compact: row.Key == "cancel");
                    if (section.Key == "objectives" && presentation.PixelChrome)
                    {
                        button.AddThemeFontSizeOverride("font_size", 12);
                        button.AutowrapMode = TextServer.AutowrapMode.Off;
                        button.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
                        if (fieldCard) TacticalHudStyle.MapOrder(button, row.DisclosedOnly || row.Key.StartsWith("scenario-hint:", StringComparison.Ordinal), presentation);
                    }
                    if (section.Key == "objectives" && !presentation.CompactHeaders)
                    {
                        TacticalHudStyle.PaperButton(button);
                    }
                    if (row.Key == "cancel" && section.Key == "unit")
                    {
                        button.Text = "×";
                        button.TooltipText = row.Label;
                        header.AddChild(button);
                    }
                    else if (row.Key == "cancel" && commandGrid is not null)
                        header.AddChild(button);
                    else if (commandGrid is not null)
                    {
                        var dense = section.Rows.Count(value => value.Key != "cancel") > 4;
                        button.CustomMinimumSize = new Vector2(98, dense ? 30 : presentation.PixelChrome ? 64 : 54);
                        button.AddThemeFontSizeOverride("font_size", presentation.NativeHud ? (dense ? 15 : 16) : (dense || presentation.PixelChrome ? 12 : 14));
                        button.Alignment = HorizontalAlignment.Center;
                        button.IconAlignment = dense ? HorizontalAlignment.Left : HorizontalAlignment.Center;
                        button.VerticalIconAlignment = dense ? VerticalAlignment.Center : VerticalAlignment.Top;
                        if (dense)
                            button.AddThemeConstantOverride("icon_max_width", presentation.NativeHud ? 20 : 18);
                        else if (presentation.PixelChrome)
                            button.AddThemeConstantOverride("icon_max_width", 32);
                        TacticalHudStyle.OrderBadge(button, presentation);
                        commandGrid.AddChild(button);
                    }
                    else
                        rowParent.AddChild(button);
                }
                else
                {
                    var textSize = section.Key == "crown" && presentation.CompactHeaders ? 12 : section.Key == "crown" ? 13
                        : section.Key == "objectives" ? presentation.TranslucentFieldChrome ? 15 : 13 : row.Key == "hp" ? 16 : 14;
                    var line = AddReadOnly(rowParent, row, textSize);
                    if (attachment)
                    {
                        attachedOptionalInstruction = line;
                        line.Visible = expanded.Contains(section.Key);
                    }
                    if (section.Key == "objectives" && !presentation.CompactHeaders)
                        foreach (var label in rows.GetChildren().OfType<HBoxContainer>().SelectMany(line => line.GetChildren().OfType<Label>()))
                            label.AddThemeColorOverride("font_color", new Color("#453921"));
                }
            }
            if (section.Key == "forecast")
                foreach (var row in section.Rows.Where(row => row.Key == "forecast-scope" || row.Key.StartsWith("hit-effect-", StringComparison.Ordinal)))
                {
                    var notice = Label(row.Label, row.Key == "forecast-scope" ? 11 : 12, Accent);
                    notice.Name = row.Key;
                    notice.TooltipText = row.Hint.Length > 0 ? row.Hint : row.Label;
                    notice.MaxLinesVisible = 1;
                    notice.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
                    group.AddChild(notice);
                }
            if (section.Key == "forecast" && presentation.InlaidChrome && !projection.Busy && target is not null)
            {
                var decisions = new HBoxContainer { Name = "ForecastOrders", Alignment = UsesSplitExchange
                    ? BoxContainer.AlignmentMode.Center : BoxContainer.AlignmentMode.End };
                decisions.AddThemeConstantOverride("separation", 8);
                foreach (var row in target.Rows.OrderBy(row => row.Key == "confirm-preview"))
                {
                    var button = Order(row, target.Key, compact: true);
                    button.CustomMinimumSize = new Vector2(row.Key == "confirm-preview" ? 116 : 78, presentation.NativeHud ? 38 : 32);
                    if (presentation.NativeHud) button.AddThemeFontSizeOverride("font_size", 16);
                    if (row.Key == "confirm-preview")
                        TacticalHudStyle.OrderBadge(button, presentation, prominent: true);
                    decisions.AddChild(button);
                }
                group.AddChild(decisions);
            }
        }
        if (presentation.TerrainContext && fieldTerrain is not null)
            RefreshTerrainContext(projection, fieldTerrain);
        var detailIndex = 0;
        foreach (var section in projection.Sections.OrderBy(section => Priority(section.Key)))
            if (details.GetNodeOrNull<Control>(section.Key) is { } group)
                details.MoveChild(group, detailIndex++);
        if (hasDossier)
        {
            var dossierTitle = DossierSection(projection)?.Title ?? "";
            var dossier = GetNodeOrNull<Button>("DossierButton");
            if (dossier is null)
            {
                dossier = new Button { Name = "DossierButton" };
                CompactButton(dossier);
                AddChild(dossier);
                WireDossier(dossier);
            }
            dossier.Text = dossierTitle;
            // Newly mounted portrait trays must remain behind a retained interactive opener.
            MoveChild(dossier, -1);
            // Keep the actual button minimum inside the brass sill, including the
            // font's ascent/descent, instead of allowing it to grow off the tray.
            var dossierTop = presentation.InlaidChrome ? -42 : -34;
            var dossierLeft = composed && projection.Portrait is not null ? unitTextLeft : 28;
            Place(dossier, 0, 1, 0, 1, dossierLeft, dossierTop, projection.Portrait is null ? 148 : portraitRight - 10, -9);
        }
        if (keepForecast && FindChild("SelectionHint", true, false) is Label forecastHint)
        {
            forecastHint.Text = projection.Hint;
            forecastHint.TooltipText = projection.Hint;
            forecastHint.Visible = showInstruction;
        }
        else if (!preserveInstruction)
        {
            var hint = Label(projection.Hint, presentation.NativeHud ? 15 : 13, Accent);
            hint.Name = "SelectionHint";
            hint.Visible = showInstruction;
            hint.TooltipText = projection.Hint;
            hint.MouseFilter = presentation.InlaidChrome ? MouseFilterEnum.Ignore : MouseFilterEnum.Pass;
            hint.MaxLinesVisible = forecast is null ? -1 : 2;
            hint.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            hint.AddThemeColorOverride("font_shadow_color", new Color("#17120c"));
            hint.AddThemeConstantOverride("shadow_outline_size", 2);
            if (forecast is not null)
            {
                var forecastGroup = (VBoxContainer)FindChild("forecast", true, false);
                forecastGroup.AddChild(hint);
            }
            else if (presentation.TranslucentFieldChrome)
            {
                if (hint.Visible)
                {
                    var strip = new Panel { Name = "InstructionTray", MouseFilter = MouseFilterEnum.Ignore };
                    strip.AddThemeStyleboxOverride("panel", TacticalHudStyle.FieldVeil("#10181d9e", 0));
                    AddChild(strip);
                    strip.AddChild(hint);
                    hint.MaxLinesVisible = 2;
                    hint.Text = string.Join("  ·  ", hint.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
                    hint.AddThemeColorOverride("font_color", new Color("#f6f1e8"));
                    hint.AddThemeConstantOverride("shadow_outline_size", 1);
                    hint.VerticalAlignment = VerticalAlignment.Center;
                    hint.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
                    hint.OffsetLeft = 12; hint.OffsetRight = -12;
                    FollowSize(strip, this, () =>
                    {
                        var party = PartyBounds(Size.X, projection.Party?.Count ?? 0);
                        var left = presentation.PortraitStage ? 310 : party.End.X + 18;
                        var limit = Size.X - ObjectiveWidth(Size.X) - 30;
                        if (limit - left < 340) { left = 20; limit = Size.X - 20; }
                        var font = hint.GetThemeFont("font");
                        var fontSize = hint.GetThemeFontSize("font_size");
                        var labelWidth = hint.Text.Split('\n').Max(line => font.GetStringSize(line, fontSize: fontSize).X);
                        var right = Math.Min(limit, left + Math.Max(200, Mathf.Ceil(labelWidth) + 26));
                        var rows = labelWidth + 26 > right - left ? 2 : 1;
                        var height = Math.Max(34, Mathf.Ceil(font.GetHeight(fontSize) * rows) + 10);
                        Place(strip, 0, 0, 0, 0, left, 52, right, 52 + height);
                    });
                }
                else
                    AddChild(hint);
            }
            else
            {
                var hintSlots = mainActions is null ? maximumActionSlots : actionSlots;
                if (mainActions is null && hint.Visible)
                {
                    var instructionTray = TacticalHudStyle.CommandTray(presentation);
                    instructionTray.Name = "InstructionTray";
                    AddChild(instructionTray);
                    Place(instructionTray, 0, 1, 0, 1, orderLeft, -50, orderLeft + hintSlots * 106 + 28, -8);
                }
                AddChild(hint);
                Place(hint, 0, 1, 0, 1, orderContentLeft, -32, orderContentLeft + hintSlots * 106, -10);
                // Native minimum sizes own wrapped text and multi-row order height.
                // Grow the existing tray upward without shrinking command targets.
                var mountedActions = mainActions is null ? null : GetNodeOrNull<Control>(mainActions.Key);
                var trayKey = mainActions is null ? "InstructionTray" : "OrderTray";
                var mountedTray = GetNodeOrNull<Control>(trayKey);
                void FitInstruction()
                {
                    if (current is null || !IsInsideTree() || !GodotObject.IsInstanceValid(hint) || !hint.IsInsideTree()
                        || !ReferenceEquals(GetNodeOrNull<Label>("SelectionHint"), hint)
                        || !GodotObject.IsInstanceValid(mountedTray) || !mountedTray!.IsInsideTree()
                        || !ReferenceEquals(GetNodeOrNull<Control>(trayKey), mountedTray)
                        || mainActions is not null && (!GodotObject.IsInstanceValid(mountedActions) || !mountedActions!.IsInsideTree()
                            || !ReferenceEquals(GetNodeOrNull<Control>(mainActions.Key), mountedActions)))
                        return;
                    var actions = mountedActions;
                    var tray = mountedTray;
                    var lines = hint.GetLineCount();
                    var textHeight = Enumerable.Range(0, lines).Sum(hint.GetLineHeight)
                        + Math.Max(0, lines - 1) * hint.GetThemeConstant("line_spacing");
                    var bottomInset = lines > 1 ? 6 : 0;
                    var extra = Math.Max(0, textHeight - 22) + bottomInset;
                    hint.OffsetBottom = -10 - bottomInset;
                    hint.OffsetTop = -32 - extra;
                    if (actions is null)
                        tray.OffsetTop = hint.OffsetTop - 10;
                    else
                    {
                        actions.OffsetBottom = -35 - extra;
                        actions.OffsetTop = actions.OffsetBottom - Math.Max(78, actions.GetCombinedMinimumSize().Y);
                        tray.OffsetTop = actions.OffsetTop - 13;
                    }
                }
                if (mountedActions is not null)
                {
                    var fit = Callable.From(FitInstruction);
                    mountedActions.Connect(Control.SignalName.MinimumSizeChanged, fit);
                    hint.TreeExiting += () =>
                    {
                        if (GodotObject.IsInstanceValid(mountedActions) && mountedActions.IsConnected(Control.SignalName.MinimumSizeChanged, fit))
                            mountedActions.Disconnect(Control.SignalName.MinimumSizeChanged, fit);
                    };
                }
                // Ellipsized labels can keep the same minimum size when font metrics change.
                // Refit after the native theme cache has handled its notification.
                hint.Connect(Control.SignalName.ThemeChanged, Callable.From(FitInstruction), (uint)ConnectFlags.Deferred);
                hint.MinimumSizeChanged += FitInstruction;
                hint.Resized += FitInstruction;
                hint.Ready += FitInstruction;
                FitInstruction();
            }
        }
        var mountedScroll = detailScroll;
        if (IsInsideTree())
            // Native container layout must finish before restoring a retained control's visibility.
            GetTree().Connect(SceneTree.SignalName.ProcessFrame, Callable.From(() =>
            {
                if (GodotObject.IsInstanceValid(this) && generation == renderedGeneration && IsInsideTree()
                    && GodotObject.IsInstanceValid(mountedScroll) && mountedScroll.IsInsideTree())
                {
                    // Restore either visible focus or a deliberate reading offset. Writing the old
                    // offset first leaves native child coordinates stale until the next layout.
                    if (preserveVisibleFocus && detailPopup?.GuiGetFocusOwner() is { } restoredFocus && mountedScroll.IsAncestorOf(restoredFocus))
                        mountedScroll.EnsureControlVisible(restoredFocus);
                    else
                        mountedScroll.ScrollVertical = scrollPosition;
                }
            }), (uint)ConnectFlags.OneShot);

        void RestoreFocus(Button button, string key)
        {
            if (focusKey != key || button.Disabled)
                return;
            Callable.From(() =>
            {
                if (GodotObject.IsInstanceValid(this) && generation == renderedGeneration && IsInsideTree()
                    && GodotObject.IsInstanceValid(button) && button.IsInsideTree() && !button.Disabled)
                    button.GrabFocus();
            }).CallDeferred();
        }
        Button Order(TacticalHudRow row, string sectionKey, bool compact = false)
        {
            var intent = row.Intent ?? throw new InvalidOperationException("An order requires a revision-bound intent.");
            var button = new Button
            {
                Text = row.Label,
                AutowrapMode = TextServer.AutowrapMode.WordSmart,
                Alignment = compact ? HorizontalAlignment.Center : HorizontalAlignment.Left,
                CustomMinimumSize = new Vector2(0, compact ? 26 : 34),
                TooltipText = row.Hint,
                Disabled = !row.Enabled || projection.Busy,
                ToggleMode = row.Selected,
                ButtonPressed = row.Selected,
                SizeFlagsHorizontal = compact ? SizeFlags.ShrinkEnd : SizeFlags.ExpandFill
            };
            if (compact)
            {
                CompactButton(button);
                button.AutowrapMode = TextServer.AutowrapMode.Off;
            }
            if (row.Icon is { } icon && art is not null)
            {
                button.Icon = art.Icon(icon);
                button.ExpandIcon = true;
                button.AddThemeConstantOverride("icon_max_width", 22);
            }
            if (row.UnitIcon is { } unitIcon && art is not null)
            {
                button.Icon = art.UnitIcon(unitIcon);
                button.ExpandIcon = true;
                button.AddThemeConstantOverride("icon_max_width", 30);
            }
            var key = sectionKey + "/" + row.Key;
            button.SetMeta("hud_key", key);
            bool CanActivate() => GodotObject.IsInstanceValid(this) && !IsQueuedForDeletion() && IsInsideTree()
                && GodotObject.IsInstanceValid(button) && !button.IsQueuedForDeletion() && button.IsInsideTree()
                && IsAncestorOf(button) && !submitted && current is { Busy: false } live && !button.Disabled
                && (!row.DisclosedOnly || button.IsVisibleInTree())
                && intent.Stamp == live.Stamp && live.Sections.FirstOrDefault(value => value.Key == sectionKey)?.Rows
                    .Any(value => SameRow(value, row) && value.Enabled) == true;
            button.Pressed += () =>
            {
                if (pendingOrder is not null || !CanActivate())
                    return;
                pendingOrder = button;
                // Publishing can rebuild this row. Finish native mouse/touch dispatch
                // before letting its owner replace the control that handled the press.
                Callable.From(() =>
                {
                    if (!ReferenceEquals(pendingOrder, button))
                        return;
                    pendingOrder = null;
                    if (!CanActivate())
                        return;
                    submitted = intent.Kind != TacticalHudIntentKind.FocusObjective;
                    IntentRequested?.Invoke(intent);
                }).CallDeferred();
            };
            RestoreFocus(button, key);
            return button;
        }
    }

    private static bool SameRow(TacticalHudRow first, TacticalHudRow second) =>
        first with
        {
            Intent = null,
            TargetCells = null
        } == second with
        {
            Intent = null,
            TargetCells = null
        }
        && (first.TargetCells ?? System.Array.Empty<BoardCell>()).SequenceEqual(second.TargetCells ?? System.Array.Empty<BoardCell>())
        && (first.Intent is null ? second.Intent is null : second.Intent is { } other
            && first.Intent with
            {
                Action = null
            } == other with
            {
                Action = null
            }
            && first.Intent.Action?.GetRawText() == other.Action?.GetRawText());

    // The projection owns terrain facts; only the text changes within an unchanged native row shape.
    private static void RefreshTileText(VBoxContainer group, TacticalHudSection section)
    {
        var heading = group.GetNode<HBoxContainer>("Heading").GetChildren().OfType<Label>().Single();
        if (heading.Text != section.Title)
            heading.Text = section.Title;
        var disclosure = group.GetChildren().OfType<Button>().Single();
        var title = (disclosure.ButtonPressed ? "−  " : "+  ") + section.Title;
        if (disclosure.Text != title)
            disclosure.Text = title;
        var labels = group.GetNode<VBoxContainer>("Content").GetChildren().OfType<HBoxContainer>()
            .Select(line => line.GetChildren().OfType<Label>().Single());
        foreach (var (label, row) in labels.Zip(section.Rows))
        {
            if (label.Text != row.Label)
                label.Text = row.Label;
            if (label.TooltipText != row.Hint)
                label.TooltipText = row.Hint;
        }
    }

    private static bool CanRefreshReadOnlyRows(TacticalHudSection section) =>
        section.Rows.All(row => row.Intent is null)
        && section.Rows.Select(row => row.Key).Distinct(StringComparer.Ordinal).Count() == section.Rows.Count;

    private void RefreshUnitDetails(VBoxContainer group, TacticalHudSection previous, TacticalHudSection next)
    {
        var heading = group.GetNode<HBoxContainer>("Heading").GetChildren().OfType<Label>().Single();
        var disclosure = group.GetChildren().OfType<Button>().Single();
        var content = group.GetNode<VBoxContainer>("Content");
        var children = content.GetChildren();
        var fragments = new Dictionary<string, (TacticalHudRow Row, HBoxContainer Line, Label Label, ProgressBar? Bar)>(StringComparer.Ordinal);
        var index = 0;
        // The previous immutable projection describes the mounted fragments; no independent row cache survives Apply.
        foreach (var row in previous.Rows)
        {
            if (index >= children.Count || children[index++] is not HBoxContainer line
                || line.GetChildren().OfType<Label>().ToArray() is not { Length: 1 } labels)
                throw new InvalidOperationException("Unit-details row does not match its mounted read-only fragment.");
            ProgressBar? bar = null;
            if (row.Gauge is not null)
            {
                if (index >= children.Count || children[index++] is not ProgressBar gauge)
                    throw new InvalidOperationException("Unit-details gauge does not match its mounted read-only fragment.");
                bar = gauge;
            }
            fragments.Add(row.Key, (row, line, labels[0], bar));
        }
        if (index != children.Count)
            throw new InvalidOperationException("Unit-details contains unexpected mounted row fragments.");

        var position = 0;
        foreach (var row in next.Rows)
        {
            if (fragments.Remove(row.Key, out var fragment)
                && fragment.Row with
                {
                    Label = row.Label,
                    Hint = row.Hint
                } == row)
            {
                if (fragment.Label.Text != row.Label)
                    fragment.Label.Text = row.Label;
                if (fragment.Label.TooltipText != row.Hint)
                    fragment.Label.TooltipText = row.Hint;
                content.MoveChild(fragment.Line, position++);
                if (fragment.Bar is not null)
                    content.MoveChild(fragment.Bar, position++);
            }
            else
            {
                if (fragment.Line is not null)
                    RemoveFragment(fragment.Line, fragment.Bar);
                var start = content.GetChildCount();
                AddReadOnly(content, row, row.Key == "hp" ? 16 : 14);
                var line = content.GetChild(start);
                var bar = row.Gauge is not null ? content.GetChild(start + 1) : null;
                content.MoveChild(line, position++);
                if (bar is not null)
                    content.MoveChild(bar, position++);
            }
        }
        foreach (var fragment in fragments.Values)
            RemoveFragment(fragment.Line, fragment.Bar);

        if (heading.Text != next.Title)
            heading.Text = next.Title;
        var title = (disclosure.ButtonPressed ? "−  " : "+  ") + DisclosureTitle(next);
        if (disclosure.Text != title)
            disclosure.Text = title;

        void RemoveFragment(Node line, Node? bar)
        {
            ReleaseTextureReferences(line);
            content.RemoveChild(line);
            line.QueueFree();
            if (bar is not null)
            {
                ReleaseTextureReferences(bar);
                content.RemoveChild(bar);
                bar.QueueFree();
            }
        }
    }

    private string DisclosureTitle(TacticalHudSection section)
    {
        if (section.Key != "objectives")
            return section.Title;
        var summary = section.Rows.FirstOrDefault(row => row.Hint.Length > 0 && row.Intent is null);
        return presentation.CompactHeaders && !presentation.PlainSurfaces && summary is not null
            ? summary.Hint + "  " + summary.Label : summary?.Label ?? section.Title;
    }

    private static bool SameTextStructure(TacticalHudSection first, TacticalHudSection second) =>
        first.Rows.Count == second.Rows.Count && first.Rows.Zip(second.Rows).All(pair =>
            pair.First.Intent is null && pair.Second.Intent is null
            && pair.First with
            {
                Label = pair.Second.Label,
                Hint = pair.Second.Hint
            } == pair.Second);

    private static bool SameSection(TacticalHudSection first, TacticalHudSection second) =>
        first.Key == second.Key && first.Title == second.Title && first.Rows.Count == second.Rows.Count
        && first.Rows.Zip(second.Rows).All(pair => SameRow(pair.First, pair.Second));

    private static bool Equivalent(TacticalHudProjection first, TacticalHudProjection second) =>
        first.Stamp == second.Stamp && first.DossierSubject == second.DossierSubject && first.Hint == second.Hint && first.Busy == second.Busy && first.Portrait == second.Portrait && first.CloseLabel == second.CloseLabel && first.ReadingHint == second.ReadingHint
        && SameParty(first.Party, second.Party)
        && (first.LandingTerrain is null ? second.LandingTerrain is null
            : second.LandingTerrain is { } landing && SameSection(first.LandingTerrain, landing))
        && first.Sections.Count == second.Sections.Count && first.Sections.Zip(second.Sections).All(pair => SameSection(pair.First, pair.Second));

    private static bool SameParty(IReadOnlyList<TacticalHudPartyMember>? first, IReadOnlyList<TacticalHudPartyMember>? second) =>
        (first ?? Array.Empty<TacticalHudPartyMember>()).SequenceEqual(second ?? Array.Empty<TacticalHudPartyMember>());

    private static bool SamePartyIdentity(IReadOnlyList<TacticalHudPartyMember>? first, IReadOnlyList<TacticalHudPartyMember>? second)
        => first is not null && second is not null && first.Count == second.Count
            && first.Zip(second).All(pair => pair.First.Id == pair.Second.Id && pair.First.Portrait == pair.Second.Portrait
                && pair.First.Name == pair.Second.Name);

    private void RefreshPartyStrip(HBoxContainer strip, TacticalHudProjection projection, TacticalHudProjection? previous = null)
    {
        if (projection.Party is not { } party) return;
        foreach (var member in party)
        {
            var before = previous?.Party?.FirstOrDefault(item => item.Id == member.Id);
            if (before == member && previous?.Busy == projection.Busy) continue;
            var button = strip.GetNode<Button>($"PartyUnit_{member.Id}");
            button.Disabled = !member.CanInspect || projection.Busy;
            button.TooltipText = $"{member.Name}  {member.Health.Value:0}/{member.Health.Maximum:0}";
            var inlaid = presentation.InlaidChrome;
            TacticalHudStyle.PartyCard(button, presentation, member.Selected);
            var portrait = button.GetNode<TextureRect>("Content/Portrait");
            portrait.Modulate = member.Ready ? Colors.White : inlaid ? new Color(.65f, .72f, .82f) : new Color(.72f,.72f,.69f);
            var status = portrait.GetNode<Panel>("ActionState");
            var badge = presentation.TranslucentFieldChrome
                ? TacticalHudStyle.FieldVeil(member.Ready ? "#203f38c0" : "#1f2b33bb", 0)
                : inlaid
                ? TacticalHudStyle.PixelPanel(member.Ready ? "#1b4753" : "#223145", 0, member.Ready ? "#8ed8d0" : "#90a6b5")
                : TacticalHudStyle.PixelPanel(member.Ready ? "#2e5a3d" : "#474d43", 0, member.Ready ? "#a4d475" : "#8a8c78");
            status.AddThemeStyleboxOverride("panel", badge);
            var mark = status.GetNode<Label>("Mark");
            mark.Text = member.Ready ? "◆" : "✓";
            mark.AddThemeColorOverride("font_color", new Color(inlaid ? "#e1fff1" : member.Ready ? "#d6f7a3" : "#d5d4bf"));
            if (inlaid && portrait.GetNodeOrNull<Control>("SelectedCorners") is { } selectionCorners)
                selectionCorners.Visible = member.Selected;
            var hp = button.GetNode<ProgressBar>("Content/Health");
            hp.MaxValue = member.Health.Maximum;
            hp.Value = member.Health.Value;
            hp.GetNode<Label>("Amount").Text = $"{member.Health.Value:0}/{member.Health.Maximum:0}";
            TacticalHudStyle.PixelHealthBar(hp, presentation, roster: true);
        }
    }

    private void RefreshTerrainContext(TacticalHudProjection projection, TacticalHudSection tile)
    {
        var crown = GetNode<Control>("crownPlate");
        var panel = GetNodeOrNull<PanelContainer>("TerrainContext");
        if (panel is null)
        {
            panel = new PanelContainer { Name = "TerrainContext", MouseFilter = MouseFilterEnum.Ignore };
            panel.AddThemeStyleboxOverride("panel", TacticalHudStyle.ReceiptPlate(presentation, 7));
            AddChild(panel);
            var content = new VBoxContainer { Name = "Content", MouseFilter = MouseFilterEnum.Ignore };
            content.AddThemeConstantOverride("separation", 1);
            panel.AddChild(content);
            var heading = new HBoxContainer { Name = "Heading", MouseFilter = MouseFilterEnum.Ignore };
            content.AddChild(heading);
            var name = Label("", 15, Accent);
            name.Name = "TerrainName";
            name.MouseFilter = MouseFilterEnum.Ignore;
            heading.AddChild(name);
            var coordinate = Label("", 12, MutedInk);
            coordinate.Name = "Coordinate";
            coordinate.HorizontalAlignment = HorizontalAlignment.Right;
            // A coordinate is a single compact fact; wrapping leaves its minimum width
            // at zero and the heading container collapses it into a vertical column.
            coordinate.AutowrapMode = TextServer.AutowrapMode.Off;
            coordinate.SizeFlagsHorizontal = SizeFlags.ShrinkEnd;
            coordinate.MouseFilter = MouseFilterEnum.Ignore;
            heading.AddChild(coordinate);
            var facts = Label("", 13, TacticalHudStyle.Ink);
            facts.Name = "Facts";
            facts.MouseFilter = MouseFilterEnum.Ignore;
            content.AddChild(facts);
            void Fit()
            {
                if (!GodotObject.IsInstanceValid(panel) || !panel.IsInsideTree()) return;
                if (presentation.TranslucentFieldChrome)
                    Place(panel, 1, 1, 1, 1, -258, -160, -14, -114);
                else
                {
                    var header = crown.GetRect();
                    var top = header.End.Y + 6;
                    Place(panel, 0, 0, 0, 0, header.Position.X, top, header.End.X, top + 52);
                }
            }
            FollowSize(panel, presentation.TranslucentFieldChrome ? this : crown, Fit);
        }
        string Fact(string key) => tile.Rows.Single(row => row.Key == key).Label;
        var nameLabel = panel.GetNode<Label>("Content/Heading/TerrainName");
        var coordinateLabel = panel.GetNode<Label>("Content/Heading/Coordinate");
        var factsLabel = panel.GetNode<Label>("Content/Facts");
        var title = projection.LandingTerrain is null
            ? projection.Sections.FirstOrDefault(section => section.Key == "site")?.Title ?? tile.Title
            : tile.Title;
        var coordinateText = Fact("coordinate");
        var factsText = string.Join("  ·  ", Fact("elevation"), Fact("defense"), Fact("cover"));
        if (nameLabel.Text != title) nameLabel.Text = title;
        if (coordinateLabel.Text != coordinateText) coordinateLabel.Text = coordinateText;
        if (factsLabel.Text != factsText) factsLabel.Text = factsText;
    }

    private Rect2 PartyBounds(float width, int count) => UsesSplitExchange
        ? new(Math.Max(454, (width - count * 71) * .5f - 80), Size.Y - 76, count * 71, 70)

        : presentation.PortraitStage
        ? new(Math.Max(410, (width - count * 69) * .5f), Size.Y - 76, count * 69, 70)
        : presentation.TranslucentFieldChrome
        ? new(260, 8, Math.Clamp(width - 580, count * 62, count * 80), 88)
        : new(260, 8, Math.Clamp(width - 580, count * 60, count * 94), width >= 1500 ? 116 : 96);

    private static float ObjectiveWidth(float width) => Math.Clamp(width - 720, 240, 288);

    internal Control? ActiveOrderSurface =>
        GetNodeOrNull<Control>("forecastPlate") ?? GetNodeOrNull<Control>("OrderTray");

    // Use the gap between the real party and objective columns if it fits.
    // Never let a transient report cover a portrait or push a command target.
    internal Rect2 ReceiptBounds(float width)
    {
        var reportWidth = width < 1100 ? 310 : 380;
        if (presentation.PortraitStage)
            return new Rect2((width - reportWidth) / 2, 8, reportWidth, 34);
        var party = PartyBounds(width, current?.Party?.Count ?? 0);
        var edge = width - 14 - ObjectiveWidth(width);
        var gap = edge - party.End.X;
        return gap >= reportWidth + 16
            ? new Rect2(party.End.X + Mathf.Floor((gap - reportWidth) / 2), party.Position.Y, reportWidth, 34)
            : new Rect2((width - reportWidth) / 2, party.End.Y + 8, reportWidth, 34);
    }

    private void MountPartyStrip(TacticalHudProjection projection, string? focusKey)
    {
        if (art is null || projection.Party is not { Count: > 0 } party)
            return;
        var strip = new HBoxContainer { Name = "PartyStrip", MouseFilter = MouseFilterEnum.Ignore };
        strip.AddThemeConstantOverride("separation", 4);
        AddChild(strip);
        void Fit()
        {
            if (!GodotObject.IsInstanceValid(strip) || !strip.IsInsideTree()) return;
            var rect = PartyBounds(Size.X, party.Count);
            Place(strip, 0, 0, 0, 0, rect.Position.X, rect.Position.Y, rect.End.X, rect.End.Y);
        }
        FollowSize(strip, this, Fit);
        foreach (var member in party)
        {
            var button = new Button { Name = $"PartyUnit_{member.Id}", CustomMinimumSize = new Vector2(56, presentation.PortraitStage ? 68 : presentation.TranslucentFieldChrome ? 86 : 96),
                SizeFlagsHorizontal = SizeFlags.ExpandFill };
            var key = $"party/{member.Id}";
            button.SetMeta("hud_key", key);
            TacticalHudStyle.PlainButton(button, presentation, 4);
            strip.AddChild(button);
            var content = new VBoxContainer { Name = "Content", MouseFilter = MouseFilterEnum.Ignore };
            content.AddThemeConstantOverride("separation", 1);
            button.AddChild(content);
            content.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            content.OffsetLeft = 5; content.OffsetTop = 5; content.OffsetRight = -5; content.OffsetBottom = -5;
            var portrait = new TextureRect
            {
                Name = "Portrait", Texture = art.Portrait(member.Portrait), TextureFilter = TextureFilterEnum.LinearWithMipmaps,
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered,
                CustomMinimumSize = new Vector2(42, presentation.PortraitStage ? 23 : presentation.TranslucentFieldChrome ? 32 : 48), SizeFlagsVertical = SizeFlags.ExpandFill,
                MouseFilter = MouseFilterEnum.Ignore
            };
            content.AddChild(portrait);
            if (presentation.InlaidChrome && !presentation.TranslucentFieldChrome)
            {
                var corners = new Control { Name = "SelectedCorners", MouseFilter = MouseFilterEnum.Ignore };
                portrait.AddChild(corners);
                corners.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
                corners.Draw += () =>
                {
                    var gold = new Color("#ffdb8c");
                    foreach (var position in new[] { Vector2.Zero, new Vector2(0, corners.Size.Y - 2),
                        new Vector2(corners.Size.X - 2, corners.Size.Y - 2) })
                    {
                        var bottom = position.Y > 0;
                        var right = position.X > 0;
                        corners.DrawRect(new Rect2(position + Vector2.Left * (right ? 8 : 0), new Vector2(10, 2)), gold);
                        corners.DrawRect(new Rect2(position + Vector2.Up * (bottom ? 8 : 0), new Vector2(2, 10)), gold);
                    }
                };
            }
            var status = new Panel { Name = "ActionState", MouseFilter = MouseFilterEnum.Ignore };
            portrait.AddChild(status);
            Place(status, 1,0,1,0,-17,0,0,17);
            var mark = new Label { Name = "Mark", HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center, MouseFilter = MouseFilterEnum.Ignore };
            mark.AddThemeFontSizeOverride("font_size", 11);
            status.AddChild(mark); mark.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            var namePlate = new Panel { Name = "NamePlate", CustomMinimumSize = new Vector2(0, 17),
                MouseFilter = MouseFilterEnum.Ignore };
            content.AddChild(namePlate);
            var name = new Label { Name = "Name", Text = member.Name, HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center, TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
                MouseFilter = MouseFilterEnum.Ignore };
            name.AddThemeFontSizeOverride("font_size", presentation.TranslucentFieldChrome ? 14 : 13);
            namePlate.AddChild(name);
            name.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            if (presentation.InlaidChrome)
            {
                // The minimum strip leaves 46 px for four CJK glyphs. Measure
                // the bundled face, not character counts or an OS fallback.
                void FitName()
                {
                    var preferred = presentation.TranslucentFieldChrome ? 14 : 13;
                    var width = name.GetThemeFont("font").GetStringSize(name.Text, fontSize: preferred).X;
                    var size = width <= name.Size.X ? preferred : presentation.TranslucentFieldChrome ? 13 : 11;
                    if (name.GetThemeFontSize("font_size") != size)
                        name.AddThemeFontSizeOverride("font_size", size);
                }
                name.Resized += FitName;
                FitName();
            }
            else
            {
                name.OffsetLeft = 2;
                name.OffsetRight = -2;
            }
            var hp = new ProgressBar
            {
                Name = "Health", ShowPercentage = false,
                CustomMinimumSize = new Vector2(0, 17), MouseFilter = MouseFilterEnum.Ignore
            };
            content.AddChild(hp);
            var amount = new Label { Name = "Amount",
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                MouseFilter = MouseFilterEnum.Ignore };
            amount.AddThemeFontSizeOverride("font_size", presentation.TranslucentFieldChrome ? 14 : 11);
            if (numericFont is not null) amount.AddThemeFontOverride("font", numericFont);
            amount.AddThemeColorOverride("font_color", new Color("#fff4d7"));
            amount.AddThemeColorOverride("font_outline_color", new Color("#2f2619"));
            amount.AddThemeConstantOverride("outline_size", presentation.InlaidChrome ? 0 : 3);
            hp.AddChild(amount);
            amount.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            if (presentation.InlaidChrome) amount.OffsetTop = -5;
            bool CanActivate() => GodotObject.IsInstanceValid(button) && button.IsInsideTree() && !button.Disabled
                && current is { Busy: false } live && live.Party?.Any(item => item.Id == member.Id && item.CanInspect) == true;
            button.Pressed += () =>
            {
                if (pendingOrder is not null || !CanActivate()) return;
                pendingOrder = button;
                var pressedStamp = current!.Stamp;
                Callable.From(() =>
                {
                    if (!ReferenceEquals(pendingOrder, button)) return;
                    pendingOrder = null;
                    if (CanActivate() && current!.Stamp == pressedStamp)
                        IntentRequested?.Invoke(new(pressedStamp, TacticalHudIntentKind.FocusUnit, Unit: member.Id));
                }).CallDeferred();
            };
            if (focusKey == key)
                Callable.From(() => { if (CanActivate()) button.GrabFocus(); }).CallDeferred();
        }
        RefreshPartyStrip(strip, projection);
    }

    // Screen removal is reversible. Restore the same layout binding on re-entry,
    // and detach it once per exit, including when a projection replaces the child.
    private static void FollowSize(Control child, Control source, Action fit)
    {
        void Attach()
        {
            source.Resized += fit;
            fit();
        }
        child.TreeEntered += Attach;
        child.TreeExiting += () => source.Resized -= fit;
        if (child.IsInsideTree()) Attach();
    }

    private static void Place(Control control, float left, float top, float right, float bottom, float x1, float y1, float x2, float y2)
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

    private StyleBoxFlat DossierSurface() => presentation.PixelChrome
        ? TacticalHudStyle.PixelPanel("#202b32", 14, "#61757b")
        : presentation.PlainSurfaces
        ? TacticalHudStyle.CartoonPanel("#223b3b", 14, "#162c2e")
        : TacticalHudStyle.Panel("#30291e", 14, "#756344");

    private static Panel CompactHeaderPlate()
    {
        var panel = new Panel();
        panel.AddThemeStyleboxOverride("panel", TacticalHudStyle.Panel("#242b2df2", 0, "#897d63"));
        return panel;
    }

    private void MountPlate(VBoxContainer content, bool paper, float left, float top, float right, float bottom, float x1, float y1, float x2, float y2)
    {
        var duel = UsesSplitExchange && content.Name == "forecast";
        var panel = new Control { Name = content.Name + "Plate", MouseFilter = duel ? MouseFilterEnum.Ignore : MouseFilterEnum.Stop,
            GrowVertical = bottom == 1 ? GrowDirection.Begin : GrowDirection.End };
        AddChild(panel);
        Place(panel, left, top, right, bottom, x1, y1, x2, y2);
        if (presentation.PixelChrome && content.Name == "objectives")
        {
            void FitWidth()
            {
                if (!GodotObject.IsInstanceValid(panel) || !panel.IsInsideTree()) return;
                panel.OffsetLeft = -14 - ObjectiveWidth(Size.X);
            }
            FollowSize(panel, this, FitWidth);
        }
        var compact = presentation.CompactHeaders && (content.Name == "crown" || content.Name == "objectives");
        Control plate = duel ? new Control() : presentation.PlainSurfaces ? TacticalHudStyle.SlatePlate(presentation) : compact ? CompactHeaderPlate() : content.Name == "crown"
            ? TacticalHudStyle.PaintedImage("battle-banner-v1.png", new Rect2(20, 180, 1960, 415))
            : paper ? TacticalHudStyle.PaintedImage("objectives-paper-v1.png", new Rect2(20, 46, 2120, 605))
            : TacticalHudStyle.CommandTray(presentation);
        plate.MouseFilter = MouseFilterEnum.Ignore;
        panel.AddChild(plate);
        plate.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        var pass = presentation.InlaidChrome && !presentation.TranslucentFieldChrome && content.Name == "crown";
        if (pass && presentation.PassBadgeArtPath is { } badge) TacticalHudStyle.MountPassBadge(plate, badge, presentation.NativeHud);
        var inset = new MarginContainer { MouseFilter = MouseFilterEnum.Ignore };
        inset.AddThemeConstantOverride("margin_left", pass ? 41 : compact ? 10 : content.Name == "crown" ? 32 : 20);
        inset.AddThemeConstantOverride("margin_right", compact ? 10 : content.Name == "crown" ? 42 : 18);
        inset.AddThemeConstantOverride("margin_top", compact ? 6 : content.Name == "crown" ? 15 : content.Name == "forecast" ? 6 : 10);
        inset.AddThemeConstantOverride("margin_bottom", compact ? 6 : 12);
        panel.AddChild(inset);
        inset.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        inset.AddChild(content);
        void FitHeight()
        {
            var minimum = inset.GetCombinedMinimumSize().Y;
            panel.CustomMinimumSize = new Vector2(0, minimum);
            if (content.Name == "objectives")
                panel.OffsetBottom = y1 + Math.Max(minimum, expanded.Contains("objectives") ? y2 - y1 : 0);
        }
        inset.MinimumSizeChanged += FitHeight;
        FitHeight();
    }

    private HBoxContainer AddReadOnly(VBoxContainer destination, TacticalHudRow row, int size)
    {
        var line = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        var texture = row.UnitIcon is { } unitIcon && art is not null ? art.UnitIcon(unitIcon) : row.Icon is { } icon ? art?.Icon(icon) : null;
        if (texture is not null)
            line.AddChild(new TextureRect { Texture = texture, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered, CustomMinimumSize = new Vector2(24, 24) });
        var heroVitals = presentation.PortraitStage && row.Key == "hp" && row.Gauge is not null;
        var label = heroVitals && row.Gauge is { } vitals
            ? Label($"{vitals.Value:0} / {vitals.Maximum:0}", 25, new Color("#f5f3e8"))
            : Label(row.Label, size, row.Key is "recipient-dies" or "attacker-dies" ? new Color("#e5a08b") : TacticalHudStyle.Ink);
        label.TooltipText = heroVitals ? row.Label : row.Hint;
        if (row.Hint.Length > 0)
            label.MouseFilter = MouseFilterEnum.Pass;
        if (heroVitals)
        {
            line.AddThemeConstantOverride("separation", 8);
            var caption = Label("HP", 13, new Color("#9fe1d0"));
            caption.Name = "VitalCaption";
            caption.AutowrapMode = TextServer.AutowrapMode.Off;
            caption.CustomMinimumSize = new Vector2(25, 0);
            caption.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
            caption.SizeFlagsVertical = SizeFlags.ShrinkCenter;
            line.AddChild(caption);
            label.Name = "VitalValue";
            label.AutowrapMode = TextServer.AutowrapMode.Off;
            if (numericFont is not null) label.AddThemeFontOverride("font", numericFont);
        }
        line.AddChild(label);
        destination.AddChild(line);
        if (presentation.InlaidChrome && row.Key == "turn")
        {
            label.AutowrapMode = TextServer.AutowrapMode.Off;
            label.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            label.AddThemeColorOverride("font_color", new Color("#95dace"));
        }
        else if (row.Selected)
            label.AddThemeColorOverride("font_color", Accent);
        else if (presentation.InlaidChrome && row.Key.StartsWith("failure:", StringComparison.Ordinal))
            label.AddThemeColorOverride("font_color", new Color("#ffb9a2"));
        else if (presentation.InlaidChrome && row.Key.StartsWith("scenario-hint:", StringComparison.Ordinal))
            label.AddThemeColorOverride("font_color", new Color("#b9cccb"));
        if (row.Gauge is { } gauge)
        {
            var bar = new ProgressBar
            {
                MinValue = 0,
                MaxValue = gauge.Maximum,
                Value = gauge.Value,
                ShowPercentage = false,
                CustomMinimumSize = new Vector2(0, 6)
            };
            if (presentation.PixelChrome) TacticalHudStyle.PixelHealthBar(bar, presentation);
            else if (gauge.Maximum > 0 && gauge.Value / gauge.Maximum <= .3)
                bar.AddThemeStyleboxOverride("fill", TacticalHudStyle.Panel("#cc926f", 0, "#cc926f"));
            destination.AddChild(bar);
        }
        return line;
    }

    private void CompactButton(Button button)
    {
        button.CustomMinimumSize = new Vector2(0, 26);
        button.AddThemeFontSizeOverride("font_size", 13);
        if (presentation.PlainSurfaces)
        {
            TacticalHudStyle.PlainButton(button, presentation, 4);
            return;
        }
        button.AddThemeStyleboxOverride("normal", TacticalHudStyle.Panel("#30291e", 4, "#756344"));
        button.AddThemeStyleboxOverride("hover", TacticalHudStyle.Panel("#655033", 4, "#b4a477"));
        button.AddThemeStyleboxOverride("pressed", TacticalHudStyle.Panel("#493b29", 4, "#b4a477"));
    }

    private static Label Label(string text, int size, Color color)
    {
        var label = new Label
        {
            Text = text,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        label.AddThemeFontSizeOverride("font_size", size);
        label.AddThemeColorOverride("font_color", color);
        return label;
    }

    private static TacticalHudSection? DossierSection(TacticalHudProjection projection) =>
        (projection.Sections.Any(section => section.Key == "unit")
            ? projection.Sections.FirstOrDefault(section => section.Key == "unit-details") : null)
        ?? projection.Sections.FirstOrDefault(section => section.Key == "site")
        ?? projection.Sections.FirstOrDefault(section => section.Key == "structure")
        ?? projection.Sections.FirstOrDefault(section => section.Key == "unit-details")
        ?? projection.Sections.FirstOrDefault(section => section.Key == "roster");

    private static int Priority(string key) => key switch
    {
        "crown" => 0,
        "unit" => 1,
        "forecast" => 2,
        "target" or "commands" => 3,
        "objectives" => 4,
        "site" => 5,
        "roster" => 90,
        "tile" => 91,
        _ => 10
    };
}
