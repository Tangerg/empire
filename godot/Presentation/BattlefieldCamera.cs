#nullable enable
using System;

namespace Empire.Presentation;

public readonly record struct CameraPoint(double X, double Y);
public readonly record struct CameraInsets(double Left, double Top, double Right, double Bottom);

/// <summary>
/// Presentation-only scroll geometry. The screen applies FieldOrigin and Zoom to its
/// single world transform; the board and canonical battle state remain unchanged.
/// </summary>
public sealed class BattlefieldCamera
{
    public const double InitialZoom = 1.25;
    public const double MinimumZoom = 0.5;
    public const double MaximumZoom = 2.2;
    private const double IllustratedZoomStep = .5;

    private readonly CameraPoint fieldSize;
    private readonly CameraInsets sceneInsets;
    private readonly CameraPoint initialFocus;
    private readonly CameraPoint? openingSpan;
    private readonly bool frameInitialGround;
    private CameraPoint viewport;
    private CameraInsets padding;
    private double pendingZoom;
    public double ZoomLimit { get; }
    public bool PixelArt { get; }
    public double MinimumAllowedZoom => PixelArt ? 1 : MinimumZoom;

    public BattlefieldCamera(CameraPoint fieldSize, CameraInsets sceneInsets, CameraPoint initialFocus, bool frameInitialGround = false, double initialZoom = InitialZoom, double zoomLimit = MaximumZoom, bool pixelArt = false, CameraPoint? openingSpan = null)
    {
        RequirePoint(fieldSize, nameof(fieldSize));
        if (fieldSize.X <= 0 || fieldSize.Y <= 0)
            throw new ArgumentOutOfRangeException(nameof(fieldSize));
        RequireInsets(sceneInsets, nameof(sceneInsets));
        RequirePoint(initialFocus, nameof(initialFocus));
        this.fieldSize = fieldSize;
        this.sceneInsets = sceneInsets;
        this.initialFocus = initialFocus;
        this.frameInitialGround = frameInitialGround;
        if (openingSpan is { } span)
        {
            RequirePoint(span, nameof(openingSpan));
            if (span.X <= 0 || span.Y <= 0)
                throw new ArgumentOutOfRangeException(nameof(openingSpan));
        }
        this.openingSpan = openingSpan;
        if (!double.IsFinite(zoomLimit) || zoomLimit < MaximumZoom)
            throw new ArgumentOutOfRangeException(nameof(zoomLimit));
        ZoomLimit = zoomLimit;
        PixelArt = pixelArt;
        if (!double.IsFinite(initialZoom) || initialZoom < MinimumAllowedZoom || initialZoom > ZoomLimit || (pixelArt && (initialZoom / IllustratedZoomStep != Math.Floor(initialZoom / IllustratedZoomStep) || ZoomLimit / IllustratedZoomStep != Math.Floor(ZoomLimit / IllustratedZoomStep))))
            throw new ArgumentOutOfRangeException(nameof(initialZoom));
        Zoom = initialZoom;
    }

    public double Zoom { get; private set; }
    public CameraPoint Scroll
    {
        get; private set;
    }
    public bool HasViewport
    {
        get; private set;
    }
    public CameraPoint FieldOrigin
    {
        get
        {
            var x = SceneOrigin.X + sceneInsets.Left * Zoom - Scroll.X;
            var y = SceneOrigin.Y + sceneInsets.Top * Zoom - Scroll.Y;
            return PixelArt ? new(Math.Round(x), Math.Round(y)) : new(x, y);
        }
    }
    public CameraPoint Position => ToField(UsefulCenter);
    public CameraPoint SafeMinimum => new(padding.Left, padding.Top);
    public CameraPoint SafeMaximum => new(viewport.X - padding.Right, viewport.Y - padding.Bottom);

    private CameraPoint SceneSize => new(
        (fieldSize.X + sceneInsets.Left + sceneInsets.Right) * Zoom,
        (fieldSize.Y + sceneInsets.Top + sceneInsets.Bottom) * Zoom);
    private CameraPoint SceneOrigin => new(
        padding.Left + Math.Max(0, (viewport.X - padding.Left - padding.Right - SceneSize.X) / 2),
        padding.Top + Math.Max(0, (viewport.Y - padding.Top - padding.Bottom - SceneSize.Y) / 2));
    private CameraPoint UsefulCenter => new(
        (padding.Left + viewport.X - padding.Right) / 2,
        (padding.Top + viewport.Y - padding.Bottom) / 2);

    /// <summary>Only the first usable layout chooses focus. Later layouts retain scroll pixels.</summary>
    public void Resize(CameraPoint viewportSize, CameraInsets viewportPadding = default)
    {
        RequirePoint(viewportSize, nameof(viewportSize));
        RequireInsets(viewportPadding, nameof(viewportPadding));
        if (viewportSize.X <= 0 || viewportSize.Y <= 0)
            return;
        viewport = viewportSize;
        padding = viewportPadding;
        if (HasViewport)
            ScrollTo(Scroll);
        else
        {
            HasViewport = true;
            // Frame the authored encounter, not every scenic corner. A compact
            // screen may need a lower initial zoom; manual pan/zoom stays owned
            // by the player on every subsequent layout.
            if (openingSpan is { } span)
                FrameBounds(new(initialFocus.X - span.X / 2, initialFocus.Y - span.Y / 2),
                    new(initialFocus.X + span.X / 2, initialFocus.Y + span.Y / 2), 0);
            else
                CenterOn(initialFocus);
            if (frameInitialGround)
            {
                // Registered ground can cover the viewport without exposing scene padding.
                // Correct only first framing, never shrink actors or limit later edge panning.
                var origin = FieldOrigin;
                var x = fieldSize.X * Zoom >= viewport.X ? Math.Clamp(origin.X, viewport.X - fieldSize.X * Zoom, 0) : origin.X;
                var y = fieldSize.Y * Zoom >= viewport.Y ? Math.Clamp(origin.Y, viewport.Y - fieldSize.Y * Zoom, 0) : origin.Y;
                ScrollTo(new(Scroll.X + origin.X - x, Scroll.Y + origin.Y - y));
            }
        }
    }

    public void CenterOn(CameraPoint fieldPoint)
    {
        RequirePoint(fieldPoint, nameof(fieldPoint));
        if (!HasViewport)
            return;
        ScrollTo(new CameraPoint(
            SceneOrigin.X + (fieldPoint.X + sceneInsets.Left) * Zoom - UsefulCenter.X,
            SceneOrigin.Y + (fieldPoint.Y + sceneInsets.Top) * Zoom - UsefulCenter.Y));
    }

    /// <summary>Frames field bounds without zooming in. False means the current viewport or legal zoom/scroll limits cannot fit the requested margin.</summary>
    public bool FrameBounds(CameraPoint minimum, CameraPoint maximum, double screenMargin)
    {
        RequirePoint(minimum, nameof(minimum));
        RequirePoint(maximum, nameof(maximum));
        if (maximum.X < minimum.X || maximum.Y < minimum.Y)
            throw new ArgumentOutOfRangeException(nameof(maximum));
        if (!double.IsFinite(screenMargin) || screenMargin < 0)
            throw new ArgumentOutOfRangeException(nameof(screenMargin));
        var extent = new CameraPoint(maximum.X - minimum.X, maximum.Y - minimum.Y);
        RequirePoint(extent, nameof(maximum));
        pendingZoom = 0;
        if (!HasViewport)
            return false;
        var availableX = Math.Max(0, viewport.X - padding.Left - padding.Right - 2 * screenMargin);
        var availableY = Math.Max(0, viewport.Y - padding.Top - padding.Bottom - 2 * screenMargin);
        var fitX = extent.X > 0 ? availableX / extent.X : Zoom;
        var fitY = extent.Y > 0 ? availableY / extent.Y : Zoom;
        var fit = Math.Min(Zoom, Math.Min(fitX, fitY));
        Zoom = Math.Clamp(PixelArt ? Math.Floor(fit / IllustratedZoomStep) * IllustratedZoomStep : fit, MinimumAllowedZoom, ZoomLimit);
        CenterOn(new(minimum.X + extent.X / 2, minimum.Y + extent.Y / 2));
        const double tolerance = 0.000001;
        return FieldOrigin.X + minimum.X * Zoom >= padding.Left + screenMargin - tolerance
            && FieldOrigin.Y + minimum.Y * Zoom >= padding.Top + screenMargin - tolerance
            && FieldOrigin.X + maximum.X * Zoom <= viewport.X - padding.Right - screenMargin + tolerance
            && FieldOrigin.Y + maximum.Y * Zoom <= viewport.Y - padding.Bottom - screenMargin + tolerance;
    }

    /// <summary>Preserves readable manual framing; otherwise pans only enough to reveal the bounds.</summary>
    public bool RevealBounds(CameraPoint minimum, CameraPoint maximum, double screenMargin)
    {
        RequirePoint(minimum, nameof(minimum));
        RequirePoint(maximum, nameof(maximum));
        if (maximum.X < minimum.X || maximum.Y < minimum.Y)
            throw new ArgumentOutOfRangeException(nameof(maximum));
        if (!double.IsFinite(screenMargin) || screenMargin < 0)
            throw new ArgumentOutOfRangeException(nameof(screenMargin));
        if (!HasViewport)
            return false;
        var left = padding.Left + screenMargin;
        var top = padding.Top + screenMargin;
        var right = viewport.X - padding.Right - screenMargin;
        var bottom = viewport.Y - padding.Bottom - screenMargin;
        if ((maximum.X - minimum.X) * Zoom > right - left || (maximum.Y - minimum.Y) * Zoom > bottom - top)
            return FrameBounds(minimum, maximum, screenMargin);
        var origin = FieldOrigin;
        var dx = Math.Clamp(0, origin.X + maximum.X * Zoom - right, origin.X + minimum.X * Zoom - left);
        var dy = Math.Clamp(0, origin.Y + maximum.Y * Zoom - bottom, origin.Y + minimum.Y * Zoom - top);
        if (dx == 0 && dy == 0)
            return true;
        pendingZoom = 0;
        ScrollTo(new(Scroll.X + dx, Scroll.Y + dy));
        const double tolerance = .000001;
        return FieldOrigin.X + minimum.X * Zoom >= left - tolerance
            && FieldOrigin.Y + minimum.Y * Zoom >= top - tolerance
            && FieldOrigin.X + maximum.X * Zoom <= right + tolerance
            && FieldOrigin.Y + maximum.Y * Zoom <= bottom + tolerance;
    }

    public void Pan(CameraPoint screenDelta)
    {
        RequirePoint(screenDelta, nameof(screenDelta));
        if (HasViewport)
            ScrollTo(new CameraPoint(Scroll.X - screenDelta.X, Scroll.Y - screenDelta.Y));
    }

    public void Reveal(CameraPoint fieldPoint, double screenMargin)
    {
        RequirePoint(fieldPoint, nameof(fieldPoint));
        if (!double.IsFinite(screenMargin) || screenMargin < 0)
            throw new ArgumentOutOfRangeException(nameof(screenMargin));
        if (!HasViewport)
            return;
        var x = FieldOrigin.X + fieldPoint.X * Zoom;
        var y = FieldOrigin.Y + fieldPoint.Y * Zoom;
        var right = viewport.X - padding.Right;
        var bottom = viewport.Y - padding.Bottom;
        var marginX = Math.Min(screenMargin, Math.Max(0, (right - padding.Left) / 2));
        var marginY = Math.Min(screenMargin, Math.Max(0, (bottom - padding.Top) / 2));
        var dx = x - Math.Max(padding.Left + marginX, Math.Min(x, right - marginX));
        var dy = y - Math.Max(padding.Top + marginY, Math.Min(y, bottom - marginY));
        if (dx != 0 || dy != 0)
            ScrollTo(new CameraPoint(Scroll.X + dx, Scroll.Y + dy));
    }

    public void QueueZoom(double delta)
    {
        if (!double.IsFinite(delta) || !double.IsFinite(pendingZoom + delta))
            throw new ArgumentOutOfRangeException(nameof(delta));
        pendingZoom += delta;
    }

    /// <summary>Call once per presentation frame, not once per wheel event.</summary>
    public bool ApplyPendingZoom()
    {
        var step = pendingZoom;
        pendingZoom = 0;
        var next = Math.Clamp(Zoom + (PixelArt ? Math.Sign(step) * IllustratedZoomStep : step), MinimumAllowedZoom, ZoomLimit);
        if (next == Zoom)
            return false;
        var center = Position;
        Zoom = next;
        if (HasViewport)
            CenterOn(center);
        return true;
    }

    /// <summary>Inverse world transform only; playable-cell validity belongs to the injected board/session.</summary>
    public CameraPoint ToField(CameraPoint viewportPoint)
    {
        RequirePoint(viewportPoint, nameof(viewportPoint));
        return new CameraPoint((viewportPoint.X - FieldOrigin.X) / Zoom, (viewportPoint.Y - FieldOrigin.Y) / Zoom);
    }

    private void ScrollTo(CameraPoint point) => Scroll = new CameraPoint(
        Math.Clamp(point.X, 0, Math.Max(0, SceneSize.X + padding.Left + padding.Right - viewport.X)),
        Math.Clamp(point.Y, 0, Math.Max(0, SceneSize.Y + padding.Top + padding.Bottom - viewport.Y)));

    private static void RequirePoint(CameraPoint point, string name)
    {
        if (!double.IsFinite(point.X) || !double.IsFinite(point.Y))
            throw new ArgumentOutOfRangeException(name);
    }

    private static void RequireInsets(CameraInsets value, string name)
    {
        if (!double.IsFinite(value.Left) || !double.IsFinite(value.Top) || !double.IsFinite(value.Right)
            || !double.IsFinite(value.Bottom) || value.Left < 0 || value.Top < 0 || value.Right < 0 || value.Bottom < 0)
            throw new ArgumentOutOfRangeException(name);
    }
}
