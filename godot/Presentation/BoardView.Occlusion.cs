#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Empire.Core.Geometry;
using Empire.Presentation.Tactical;
using Godot;

namespace Empire.Presentation;

public partial class BoardView
{
    private const float CueRadius = 10;
    private static readonly Vector2[] MoveHit = [new(-6,-1), new(-2,-5), new(2,-5), new(6,-1), new(6,1), new(0,5), new(-6,1)];
    private static readonly Vector2[] UnitCueHit = [new(-7,-9), new(7,-9), new(7,5), new(0,10), new(-7,5)];
    private readonly List<(Node2D Marker, BoardCell Cell)> _movePins = new();
    private IReadOnlyList<BoardCell> _pinStops = Array.Empty<BoardCell>();

    // Standing figures may cover an entire rear diamond. Give only a legal,
    // empty stop an explicit foreground target; never silently click through
    // a character. Pin ownership lasts for this selection, not one idle frame.
    private void ShowMovePins(TacticalSelectionOverlay selection)
    {
        if (_projection is null || _pinStops.SequenceEqual(selection.Move)) return;
        foreach (var pin in _movePins) RemoveEffect(pin.Marker);
        _movePins.Clear();
        _pinStops = selection.Move;
        foreach (var cell in _pinStops)
        {
            if (cell == selection.Selected) continue;
            var ground = new Coord(cell.X, cell.Y);
            var at = Projection.CellCenter(ground);
            if (Projection.Pick(at)?.Cell != ground || PickScene(at) is not { Kind: TacticalHitKind.Unit } hit
                || hit.Cell == cell) continue;
            Node2D pin;
            if (_scene?.BattleArt?.Markers?.MovePin is { } path)
                pin = CueSprite(path, new(13, 11), at);
            else
            {
                var classic = new Polygon2D { Position = at, Polygon = MoveHit, Color = new Color("#0f3145") };
                classic.AddChild(new Polygon2D
                {
                    Polygon = [new(-5,0),new(0,-4),new(5,0),new(0,4)], Color = new Color("#83e9ef")
                });
                classic.AddChild(new Polygon2D
                {
                    Polygon = [new(-3,0),new(0,-2),new(3,0),new(0,2)], Color = new Color("#15506d")
                });
                pin = classic;
            }
            pin.Name = $"MovePin_{cell.X}_{cell.Y}";
            pin.ZAsRelative = false;
            pin.ZIndex = 2046;
            _projection.AddChild(pin);
            _movePins.Add((pin, cell));
        }
    }

    private TacticalHit? PickMovePin(Vector2 point)
    {
        foreach (var (marker, cell) in _movePins)
            if (marker.IsVisibleInTree() && Geometry2D.IsPointInPolygon(point - marker.Position, MoveHit))
                return TacticalHit.Ground(cell);
        return null;
    }

    // A settled projection owns stationary geometry; idle frame selection is its only changing shape input.
    // Cache values, never nodes, and retire them with the projection or its transform.
    private const int OcclusionPoseCapacity = 128;
    private sealed record OcclusionCue(int UnitId, Coord Cell, int Owner, Vector2 Contact, Vector2 Center);
    private sealed record OcclusionLayout(OcclusionCue[] Cues, string[] Diagnostics);
    private readonly Dictionary<string, OcclusionLayout> _occlusionPoses = new(StringComparer.Ordinal);
    private readonly Queue<string> _occlusionPoseOrder = new();
    private Transform2D? _occlusionPoseTransform;
    private readonly List<(Node2D Marker, Line2D Leader, Coord Cell, int UnitId)> _unitCues = new();
    private (BoardCell? Selected, BoardCell? Cursor, BoardCell? Preview) _unitCueFocus;
    private void UpdateOcclusionCueFocus(TacticalSelectionOverlay selection)
    {
        _unitCueFocus = (selection.Selected, selection.Cursor, selection.HoverTarget);
        foreach (var (marker, leader, cell, _) in _unitCues)
            StyleOcclusionCue(marker, leader, cell);
    }

    // Only active inspection of a revealed unit can ask for its crowded
    // footprint. The rear cell is identified by the existing paint depth.
    public IReadOnlyList<BoardCell> CrowdedFootprints(TacticalSelectionOverlay selection)
    {
        if (_scene?.ContextualOcclusionCues != true || IsPresenting)
            return [];
        var focus = selection.HoverTarget ?? selection.Cursor ?? selection.Selected;
        if (focus is not { } cell)
            return [];
        var painted = _standing.Where(entry => entry.UnitId is not null && entry.Visual is not null
            && StandingVisual.IsVisibleWithin(entry.Visual.Node, this)).ToArray();
        var focal = painted.FirstOrDefault(entry => entry.SelectionCell is { } at && at.X == cell.X && at.Y == cell.Y);
        if (focal is null)
            return [];
        foreach (var other in painted.Where(entry => entry != focal)
                     .OrderBy(entry => entry.Node.Position.DistanceSquaredTo(focal.Node.Position)))
        {
            var front = CompareDrawOrder(focal.Node, focal.Node.ZIndex, other.Node, other.Node.ZIndex) < 0 ? focal : other;
            var rear = front == focal ? other : focal;
            var foot = rear.Node.Position;
            // A stable patch at the foot, not a weapon tip in one idle frame.
            var covers = new[] { -3f, 0f, 3f }.Count(dx =>
                front.Visual!.Covers(ToGlobal(foot + new Vector2(dx, -3))));
            if (covers < 2)
                continue;
            var pair = other.SelectionCell!.Value;
            return [cell, new BoardCell(pair.X, pair.Y)];
        }
        return [];
    }

    private void StyleOcclusionCue(Node2D marker, Line2D leader, Coord cell)
    {
        var point = new BoardCell(cell.X, cell.Y);
        var focused = point == _unitCueFocus.Selected || point == _unitCueFocus.Cursor || point == _unitCueFocus.Preview;
        marker.Modulate = new Color(marker.Modulate, focused ? 1f : .78f);
        leader.Modulate = new Color(1, 1, 1, focused ? 1f : .28f);
    }
    private Node2D? _cueLayer;
    private IReadOnlyDictionary<int, Color>? _occlusionColors;
    private IReadOnlyList<string> _projectionDiagnostics = Array.Empty<string>();

    private void ClearOcclusionPoses()
    {
        _occlusionPoses.Clear();
        _occlusionPoseOrder.Clear();
        _occlusionPoseTransform = null;
    }

    internal void RefreshOcclusionCues()
    {
        ClearOcclusionPoses();
        RefreshIdleOcclusionCues();
    }

    private void RefreshIdleOcclusionCues()
    {
        if (_projection is null || _occlusionColors is null)
            return;
        if (IsPresenting || _occlusionPoseTransform != GlobalTransform)
            ClearOcclusionPoses();
        _occlusionPoseTransform = GlobalTransform;
        var pose = string.Join(";", _idleActors.OrderBy(pair => pair.Key.GetInstanceId())
            .Select(pair => $"{pair.Key.GetInstanceId()}:{pair.Value.Frame}"));
        if (!_occlusionPoses.TryGetValue(pose, out var layout))
        {
            layout = CalculateOcclusionLayout();
            if (_occlusionPoses.Count == OcclusionPoseCapacity)
                _occlusionPoses.Remove(_occlusionPoseOrder.Dequeue());
            _occlusionPoses.Add(pose, layout);
            _occlusionPoseOrder.Enqueue(pose);
        }
        if (_cueLayer is not null)
            RemoveEffect(_cueLayer);
        RenderOcclusionLayout(layout, _occlusionColors);
        _diagnostics = _projectionDiagnostics.Concat(layout.Diagnostics)
            .Distinct(StringComparer.Ordinal).ToList().AsReadOnly();
    }

    private OcclusionLayout CalculateOcclusionLayout()
    {
        var diagnostics = new List<string>();
        var cues = new List<OcclusionCue>();
        var materials = _standing.Where(entry => entry.Visual is { } visual && StandingVisual.IsVisibleWithin(visual.Node, this) && visual.Node.Modulate.A > 0)
            .Select(entry => (Entry: entry, Visual: entry.Visual!, Bounds: entry.Visual!.GlobalBounds)).ToArray();
        var frames = _scenery!.GetNode<Node2D>("AuthoredFrame").GetChildren().OfType<Sprite2D>()
            .Where(sprite => StandingVisual.IsVisibleWithin(sprite, this) && sprite.Modulate.A > 0)
            .Select(sprite => (Visual: (StandingVisual)new SpriteStandingVisual(sprite), Bounds: new SpriteStandingVisual(sprite).GlobalBounds)).ToArray();
        var blockers = materials.Select(item => (item.Visual, item.Bounds)).Concat(frames).ToArray();
        var surfaces = Projection.Faces.Select(face => new[] { face.ProjectedA, face.ProjectedB, face.ProjectedC, face.ProjectedD }.Select(ToGlobal).ToArray())
            .Concat(_standing.Where(entry => entry.Surface is not null).SelectMany(entry => entry.Surface!.PointerPolygons(this)))
            .Select(polygon => (Polygon: polygon, Bounds: StandingVisual.BoundsOf(polygon))).ToArray();
        foreach (var actor in _standing.Where(entry => entry.UnitId is not null).OrderBy(entry => entry.UnitId))
        {
            var sprite = actor.Node.GetNode<Sprite2D>("AuthoredSprite");
            var actorBounds = actor.Visual!.GlobalBounds;
            var foreground = materials.Where(item => item.Entry.UnitId is null && item.Bounds.Intersects(actorBounds)
                && CompareDrawOrder(item.Entry.Node, item.Entry.Node.ZIndex, actor.Node, actor.Node.ZIndex) < 0).ToArray();
            if (foreground.Length == 0)
                continue;
            var rect = sprite.GetRect();
            var step = Math.Max(1, Math.Min(rect.Size.X, rect.Size.Y) / 16);
            var sampled = 0;
            var obscured = 0;
            var top = float.PositiveInfinity;
            for (var y = rect.Position.Y + step / 2; y < rect.End.Y; y += step)
                for (var x = rect.Position.X + step / 2; x < rect.End.X; x += step)
                {
                    var pixel = new Vector2(x, y);
                    if (!sprite.IsPixelOpaque(pixel))
                        continue;
                    sampled++;
                    var global = sprite.ToGlobal(pixel);
                    top = Math.Min(top, ToLocal(global).Y);
                    if (frames.Any(frame => frame.Bounds.HasPoint(global) && frame.Visual.Covers(global)))
                        continue;
                    if (foreground.Any(item => item.Bounds.HasPoint(global) && item.Visual.Covers(global)))
                        obscured++;
                }
            // A cue identifies a mostly covered, already render-visible actor; it never reveals a fog-filtered actor.
            if (sampled == 0 || obscured * 2 < sampled)
                continue;
            var head = new Vector2(actor.Node.Position.X, top - CueRadius - 4);
            const int spacing = 24;
            var firstColumn = (int)Math.Ceiling((CueRadius - head.X) / spacing);
            var lastColumn = (int)Math.Floor((FieldSize.X - CueRadius - head.X) / spacing);
            var firstRow = (int)Math.Ceiling((CueRadius - head.Y) / spacing);
            var lastRow = (int)Math.Floor((FieldSize.Y - CueRadius - head.Y) / spacing);
            var candidates = from row in Enumerable.Range(firstRow, Math.Max(0, lastRow - firstRow + 1))
                             from column in Enumerable.Range(firstColumn, Math.Max(0, lastColumn - firstColumn + 1))
                             select head + new Vector2(column * spacing, row * spacing);
            var position = candidates.OrderBy(point => point.DistanceSquaredTo(head)).Where(point => CueFits(point, blockers, surfaces, cues)).Select(point => (Vector2?)point).FirstOrDefault();
            if (position is not { } center)
            {
                diagnostics.Add($"No unobstructed occlusion cue position for unit {actor.UnitId}.");
                continue;
            }
            // A contextual pin is a pointer affordance, not decoration.
            // Do not publish it over a wall that the same pointer would reject.
            if (_scene?.ContextualOcclusionCues == true && CueBlocked(ToGlobal(center)))
                continue;
            cues.Add(new(actor.UnitId!.Value, actor.SelectionCell!.Value, actor.Node.GetMeta("owner").AsInt32(), actor.Node.Position, center));
        }
        return new(cues.ToArray(), diagnostics.ToArray());
    }

    private void RenderOcclusionLayout(OcclusionLayout layout, IReadOnlyDictionary<int, Color> colors)
    {
        _unitCues.Clear();
        _cueLayer = new Node2D { Name = "OccludedUnitCues", ZAsRelative = false, ZIndex = 2047, Visible = !IsPresenting };
        _projection!.AddChild(_cueLayer);
        foreach (var cue in layout.Cues)
        {
            Node2D marker = _scene?.BattleArt?.Markers?.UnitCue is { } path
                ? CueSprite(path, new(14, 19), cue.Center, colors[cue.Owner].Lightened(.46f))
                : ClassicUnitCue(cue.Center, colors[cue.Owner]);
            marker.Name = $"UnitCue_{cue.UnitId}";
            var leader = new Line2D
            {
                Name = $"UnitCueLeader_{cue.UnitId}",
                Points = [cue.Contact, cue.Center],
                Width = 1,
                DefaultColor = new Color(0.94f, 0.9f, 0.76f, 0.7f),
                Antialiased = true
            };
            _cueLayer.AddChild(leader);
            _cueLayer.AddChild(marker);
            _unitCues.Add((marker, leader, cue.Cell, cue.UnitId));
            if (_scene?.ContextualOcclusionCues == true)
                StyleOcclusionCue(marker, leader, cue.Cell);
        }
    }

    private static Sprite2D CueSprite(string path, Vector2 size, Vector2 position, Color? tint = null)
    {
        var texture = GD.Load<Texture2D>(path) ?? throw new InvalidOperationException($"Missing authored waypoint or unit cue: {path}");
        return new Sprite2D
        {
            Position = position, Texture = texture, Scale = size / texture.GetSize(),
            TextureFilter = CanvasItem.TextureFilterEnum.Nearest, Modulate = tint ?? Colors.White
        };
    }

    private static Polygon2D ClassicUnitCue(Vector2 position, Color color)
    {
        var marker = new Polygon2D { Position = position, Polygon = UnitCueHit, Color = color };
        marker.AddChild(new Line2D
        {
            Points = marker.Polygon.Append(marker.Polygon[0]).ToArray(),
            Width = 1.1f,
            DefaultColor = new Color(0.88f, 0.82f, 0.64f),
            Antialiased = true
        });
        marker.AddChild(new Polygon2D
        {
            Position = new(0, -3),
            Color = Colors.White,
            Polygon = Enumerable.Range(0, 16).Select(index => Vector2.FromAngle(index * Mathf.Tau / 16) * 2.5f).ToArray()
        });
        marker.AddChild(new Polygon2D { Color = Colors.White, Polygon = [new(-3.5f, 4), new(-2.5f, .5f), new(2.5f, .5f), new(3.5f, 4)] });
        return marker;
    }

    private bool CueFits(Vector2 center, IReadOnlyList<(StandingVisual Visual, Rect2 Bounds)> blockers,
        IReadOnlyList<(Vector2[] Polygon, Rect2 Bounds)> surfaces, IReadOnlyList<OcclusionCue> cues)
    {
        if (center.X < CueRadius || center.Y < CueRadius || center.X > FieldSize.X - CueRadius || center.Y > FieldSize.Y - CueRadius
            || cues.Any(cue => cue.Center.DistanceTo(center) < 2 * CueRadius + 4))
            return false;
        // Test the actual filled polygon against pointer material, rather than sampling a grid that can miss thin posts.
        var polygon = Enumerable.Range(0, 24).Select(index => ToGlobal(center + Vector2.FromAngle(index * Mathf.Tau / 24) * CueRadius)).ToArray();
        var bounds = StandingVisual.BoundsOf(polygon);
        if (blockers.Any(blocker => blocker.Bounds.Intersects(bounds) && blocker.Visual.IntersectsPointer(polygon))
            || surfaces.Any(surface => surface.Bounds.Intersects(bounds) && Geometry2D.IntersectPolygons(surface.Polygon, polygon).Count > 0))
            return false;
        return true;
    }

    private bool FrameCovers(Vector2 global) => _scenery!.GetNode<Node2D>("AuthoredFrame").GetChildren().OfType<Sprite2D>()
        .Any(sprite => sprite.IsVisibleInTree() && sprite.Modulate.A > 0 && sprite.IsPixelOpaque(sprite.ToLocal(global)));

    private bool CueBlocked(Vector2 global) => FrameCovers(global) || Projection.Pick(ToLocal(global)) is { Cell: null }
        || _standing.Any(entry => entry.Surface?.HitPolygon(global) is not null) || _standing.Any(entry => entry.UnitId is null
        && entry.Visual is { } material && material.Node.IsVisibleInTree() && material.Node.Modulate.A > 0
        && material.Covers(global) && material.ContainsPointer(global));

    private TacticalHit? PickCue(Vector2 fieldPoint)
    {
        if (_unitCues.Count == 0 || IsPresenting || _cueLayer is null || !_cueLayer.IsVisibleInTree())
            return null;
        var global = ToGlobal(fieldPoint);
        foreach (var (marker, _, cell, id) in _unitCues)
            if (marker.IsVisibleInTree() && Geometry2D.IsPointInPolygon(_cueLayer.ToLocal(global) - marker.Position, UnitCueHit))
                return CueBlocked(global) ? null : TacticalHit.Unit(new(cell.X, cell.Y), id);
        return null;
    }
}
