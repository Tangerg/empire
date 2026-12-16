#nullable enable
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Empire.Presentation.Tactical;

namespace Empire.Presentation;

/// <summary>One session projection, drawn in the source range/path and cursor planes.</summary>
public partial class BoardOverlay : Node2D
{
    private TacticalSelectionOverlay? _tactical;
    private BoardProjection? _projection;
    private BoardCell[] _unseen = [];
    private BoardCell[] _objective = [];
    internal IReadOnlyList<BoardCell> ObjectiveCells => System.Array.AsReadOnly(_objective);
    private KeyValuePair<BoardCell, double>[] _incoming = [];
    private FrozenSet<BoardCell> _interactiveCells = FrozenSet<BoardCell>.Empty;
    private BoardDecorations? _resources;
    private Texture2D? _objectivePin;
    private string? _decorationPath;
    private bool _projectedMoveStops;
    private IReadOnlyList<BoardCell> _crowdedFootprints = [];
    private readonly List<BoardRangePlane> _ranges = new();
    private readonly Dictionary<int, BoardSurfacePatch[]> _rangePatches = new();
    private readonly Dictionary<int, FrozenSet<BoardCell>> _rangeCells = new();
    private readonly Dictionary<int, (int Start, int End)> _rangeIntervals = new();
    internal int RangeDepth => _ranges.Count == 0 ? -2 : _ranges[0].ZIndex;
    internal int OwnedTextureCount => _resources?.TextureCount ?? 0;

    public override void _EnterTree()
    {
        _resources = new(BoardDecorationDocument.Load(_decorationPath));
        ZIndex = 3000;
        TextureFilter = TextureFilterEnum.Linear;
        if (_projection is not null)
            _projection.DepthPartitionsChanged += RebuildRangePlanes;
        RebuildRangePlanes();
    }
    public void ConfigureDecorations(string? path, string? objectivePin = null, bool projectedMoveStops = false)
    {
        var footprintChanged = _projectedMoveStops != projectedMoveStops;
        _projectedMoveStops = projectedMoveStops;
        _objectivePin = objectivePin is null ? null
            : GD.Load<Texture2D>(objectivePin) ?? throw new System.InvalidOperationException($"Missing objective pin: {objectivePin}");
        if (_decorationPath == path)
        {
            if (footprintChanged) RedrawPlanes();
            return;
        }
        _decorationPath = path;
        if (!IsInsideTree())
            return;
        var replacement = new BoardDecorations(BoardDecorationDocument.Load(path));
        RenderingServer.CanvasItemClear(GetCanvasItem());
        foreach (var plane in _ranges)
            RenderingServer.CanvasItemClear(plane.GetCanvasItem());
        _resources?.Dispose();
        _resources = replacement;
        RedrawPlanes();
    }
    public override void _ExitTree()
    {
        // Clear retained draw commands before releasing the textures they reference.
        RenderingServer.CanvasItemClear(GetCanvasItem());
        if (_projection is not null)
            _projection.DepthPartitionsChanged -= RebuildRangePlanes;
        ClearRangePlanes();
        _resources?.Dispose();
        _resources = null;
    }
    public void ShowPublicState(BoardProjection projection, IReadOnlySet<BoardCell> interactiveCells, IReadOnlySet<BoardCell>? visible,
        IReadOnlyDictionary<BoardCell, double>? incoming)
    {
        var changed = !ReferenceEquals(_projection, projection);
        System.ArgumentNullException.ThrowIfNull(projection);
        if (changed && IsInsideTree() && _projection is not null)
            _projection.DepthPartitionsChanged -= RebuildRangePlanes;
        _projection = projection;
        if (changed && IsInsideTree())
        {
            _projection.DepthPartitionsChanged += RebuildRangePlanes;
            RebuildRangePlanes();
        }
        var unseen = visible is null ? System.Array.Empty<BoardCell>() : interactiveCells.Where(cell => !visible.Contains(cell))
            .OrderBy(cell => cell.Y).ThenBy(cell => cell.X).ToArray();
        var nextIncoming = incoming?.ToArray() ?? [];
        var rangesChanged = changed || !_interactiveCells.SetEquals(interactiveCells) || !_unseen.SequenceEqual(unseen) || !_incoming.SequenceEqual(nextIncoming);
        _interactiveCells = interactiveCells.ToFrozenSet();
        _unseen = unseen;
        _incoming = nextIncoming;
        if (rangesChanged)
            RedrawPlanes();
    }
    public void ShowTactical(TacticalSelectionOverlay projection)
    {
        var before = _tactical;
        _tactical = projection;
        var pathChanged = before is null || !before.Path.SequenceEqual(projection.Path);
        if (before is null || before.Selected != projection.Selected || before.Cursor != projection.Cursor
            || _projectedMoveStops && pathChanged)
            QueueRedraw();
        if (before is null || !before.Move.SequenceEqual(projection.Move)
            || !before.Attack.SequenceEqual(projection.Attack) || !before.Helpful.SequenceEqual(projection.Helpful)
            || !before.Controlled.SequenceEqual(projection.Controlled) || !before.Threat.SequenceEqual(projection.Threat)
            || pathChanged || _projectedMoveStops && before.Cursor != projection.Cursor)
            foreach (var plane in _ranges)
                plane.QueueRedraw();
    }
    public void ShowCrowdedFootprints(IReadOnlyList<BoardCell> cells)
    {
        if (_crowdedFootprints.SequenceEqual(cells))
            return;
        _crowdedFootprints = cells;
        QueueRedraw();
        foreach (var plane in _ranges)
            plane.QueueRedraw();
    }

    public void ShowObjective(IReadOnlyList<BoardCell> cells)
    {
        if (_objective.SequenceEqual(cells))
            return;
        _objective = cells.ToArray();
        RedrawPlanes();
    }

    private void RedrawPlanes()
    {
        QueueRedraw();
        foreach (var plane in _ranges)
            plane.QueueRedraw();
    }
    private void ClearRangePlanes()
    {
        foreach (var plane in _ranges)
        {
            RenderingServer.CanvasItemClear(plane.GetCanvasItem());
            plane.OwnerOverlay = null;
            RemoveChild(plane);
            plane.Free();
        }
        _ranges.Clear();
        _rangePatches.Clear();
        _rangeCells.Clear();
        _rangeIntervals.Clear();
    }
    private void RebuildRangePlanes()
    {
        if (_projection is null)
        {
            ClearRangePlanes();
            return;
        }
        var planes = new List<BoardRangePlane>();
        var candidates = new Dictionary<int, BoardSurfacePatch[]>();
        var intervals = new Dictionary<int, (int Start, int End)>();
        try
        {
            foreach (var partition in _projection.DepthPartitions)
            {
                var depth = _projection.LayerAtDepth(partition.StartDepth, BoardDepthLayer.Range);
                var patches = partition.Patches.Where(patch => _projection.IsInteractiveCell(patch.Source.Cell)).ToArray();
                if (patches.Length == 0) continue;
                candidates.Add(depth, patches);
                intervals.Add(depth, (partition.StartDepth, partition.EndDepthExclusive));
                planes.Add(new BoardRangePlane
                {
                    Name = $"SourceRangeAndPath_{depth}",
                    OwnerOverlay = this,
                    ZAsRelative = false,
                    ZIndex = depth,
                });
            }
        }
        catch
        {
            foreach (var plane in planes)
                plane.Free();
            throw;
        }
        ClearRangePlanes();
        foreach (var pair in candidates)
        {
            _rangePatches.Add(pair.Key, pair.Value);
            _rangeCells.Add(pair.Key, pair.Value.Select(patch => new BoardCell(patch.Source.Cell.X, patch.Source.Cell.Y)).ToFrozenSet());
        }
        foreach (var pair in intervals)
            _rangeIntervals.Add(pair.Key, pair.Value);
        foreach (var plane in planes)
        {
            _ranges.Add(plane);
            AddChild(plane);
        }
    }
    internal bool Contains(BoardCell cell) => _interactiveCells.Contains(cell);
    internal IEnumerable<(string Role, BoardCell Cell)> RangeOrder()
    {
        if (_tactical is { } before)
        {
            foreach (var cell in before.Threat.Where(Contains))
                yield return ("threat", cell);
            foreach (var cell in before.Controlled.Where(Contains))
                yield return ("controlled", cell);
        }
        foreach (var pair in _incoming.Where(pair => Contains(pair.Key)))
            yield return ("incoming", pair.Key);
        if (_tactical is { } tactical)
        {
            foreach (var cell in tactical.Move.Where(cell => Contains(cell) && !tactical.Attack.Contains(cell)))
                yield return ("move", cell);
            foreach (var cell in tactical.Helpful.Where(Contains))
                yield return ("heal", cell);
            foreach (var cell in tactical.Attack.Where(Contains))
                yield return ("attack", cell);
        }
        foreach (var cell in _unseen.Where(Contains))
            yield return ("fog", cell);
        if (_resources?.HasSpot("objective") == true)
            foreach (var cell in _objective.Where(Contains))
                yield return ("objective", cell);
    }
    internal void DrawRanges(Node2D canvas)
    {
        if (_resources is null || _projection is null)
            return;
        var localRanges = RangeOrder().Where(item => _rangeCells[canvas.ZIndex].Contains(item.Cell)).ToArray();
        foreach (var group in localRanges.GroupBy(item => item.Role))
            BoardDecorations.DrawProjected(canvas, _resources.Spot(group.Key),
                group.Select(item => new Vector2(item.Cell.X * 32, item.Cell.Y * 32)).ToArray(), _rangePatches[canvas.ZIndex]);
        foreach (var (role, cell) in localRanges)
        {
            if (role == "incoming" && _projection.Depth(new(cell.X * 32 + 16, cell.Y * 32 + 16)) >= _rangeIntervals[canvas.ZIndex].Start
                && _projection.Depth(new(cell.X * 32 + 16, cell.Y * 32 + 16)) < _rangeIntervals[canvas.ZIndex].End)
            {
                var text = _incoming.First(pair => pair.Key == cell).Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
                var font = ThemeDB.FallbackFont;
                var width = font.GetStringSize(text, fontSize: 11).X;
                canvas.DrawString(font, _projection.Project(new(cell.X * 32 + 16, cell.Y * 32 + 20)) - new Vector2(width / 2, 0), text, fontSize: 11, modulate: new Color("#2a1a00"));
            }
        }
        if (_tactical is { Path.Count: >= 2 } tactical && _resources.Path(tactical.Path) is { } path)
            DrawDecoration(canvas, path, Vector2.Zero);
        var destination = OutlinedMoveStop;
        if (destination is { } stop && _rangeCells[canvas.ZIndex].Contains(stop))
            DrawFootprint(canvas, stop);
        foreach (var cell in _crowdedFootprints)
            if (cell != destination && _rangeCells[canvas.ZIndex].Contains(cell))
                DrawFootprint(canvas, cell, cell == _crowdedFootprints[0] ? AccentFootprint : SecondaryFootprint);
    }

    internal BoardCell? OutlinedMoveStop => _projectedMoveStops && _tactical is { Cursor: { } cursor, Path.Count: >= 2 } tactical
        && cursor == tactical.Path[^1] && Contains(cursor) ? cursor : null;

    private readonly record struct Edge(Vector2 A, Vector2 B, Vector2 LogicalA, Vector2 LogicalB);

    private IEnumerable<Edge> VisiblePerimeter(BoardCell cell)
    {
        var edges = _projection!.Triangles.Where(t => t.Cell.X == cell.X && t.Cell.Y == cell.Y)
            .SelectMany(t => new[]
            {
                new Edge(t.ProjectedA, t.ProjectedB, t.LogicalA, t.LogicalB),
                new Edge(t.ProjectedB, t.ProjectedC, t.LogicalB, t.LogicalC),
                new Edge(t.ProjectedC, t.ProjectedA, t.LogicalC, t.LogicalA)
            }).ToArray();
        return edges.Where(e => edges.Count(other =>
            other.A == e.A && other.B == e.B || other.A == e.B && other.B == e.A) == 1);
    }

    private static readonly Color AccentFootprint = new("#f8e1ad");
    private static readonly Color SecondaryFootprint = new("#f2e9ceaf");

    private void DrawFootprint(Node2D canvas, BoardCell cell, Color? line = null)
    {
        var (start, end) = _rangeIntervals[canvas.ZIndex];
        foreach (var edge in VisiblePerimeter(cell))
        {
            var depthA = _projection!.Depth(edge.LogicalA);
            var depthB = _projection.Depth(edge.LogicalB);
            var delta = depthB - depthA;
            float first = 0, last = 1;
            if (Mathf.IsZeroApprox(delta))
            {
                if (depthA < start || depthA >= end) continue;
            }
            else
            {
                var a = (start - depthA) / delta;
                var b = (end - depthA) / delta;
                first = Mathf.Clamp(Math.Min(a, b), 0, 1);
                last = Mathf.Clamp(Math.Max(a, b), 0, 1);
                if (last <= first) continue;
            }
            // The visible shape is the registered navigable surface: clip each
            // edge into the same depth bands as the route and actors, not a
            // screen-space diamond floating above a cliff or an adjacent unit.
            var from = edge.A.Lerp(edge.B, first);
            var to = edge.A.Lerp(edge.B, last);
            canvas.DrawLine(from, to, new Color("#183a40ce"), 1.55f, true);
            canvas.DrawLine(from, to, line ?? new Color("#a8eeed"), .72f, true);
        }
    }
    public override void _Draw()
    {
        if (_resources is null || _projection is null)
            return;
        // Public task geometry sits above fog without exposing actors or terrain facts.
        // Use the authored surface triangles, not a second square/isometric projection.
        foreach (var cell in _resources.HasSpot("objective") ? System.Array.Empty<BoardCell>() : _objective.Where(Contains))
        {
            foreach (var edge in VisiblePerimeter(cell))
            {
                DrawLine(edge.A, edge.B, new Color("#30251c"), 4, true);
                DrawLine(edge.A, edge.B, new Color("#ffe39a"), 2, true);
            }
        }
        // Keep the authored pin just over the public landing surface, not
        // at actor-head height where a short projection can put it on another bank.
        // Ground corners still use their own terrain and actor depth bands.
        if (_resources.HasSpot("objective") && _objective.Length == 1 && Contains(_objective[0]))
        {
            var cell = _objective[0];
            var contact = _projection.CellContact(new(cell.X, cell.Y));
            if (_objectivePin is { } pin)
                DrawTextureRect(pin, new Rect2(contact + new Vector2(-7, -24), new Vector2(14, 14)), false);
            else
            {
                var point = contact + new Vector2(0, -45);
                DrawColoredPolygon([point + new Vector2(-6, -9), point + new Vector2(6, -9),
                    point + new Vector2(0, 0)], new Color("#402d19"));
                DrawColoredPolygon([point + new Vector2(-4, -7), point + new Vector2(4, -7),
                    point + new Vector2(0, -2)], new Color("#ffe39a"));
            }
        }
        // The two real ground shapes already identify an active crowd.
        // Do not stack the upright selection rings on the front unit's body.
        if (_tactical?.Selected is { } selected && Contains(selected) && !_crowdedFootprints.Contains(selected))
            DrawRing("selection", selected);
        if (_tactical?.Cursor is { } cursor && Contains(cursor) && OutlinedMoveStop != cursor && !_crowdedFootprints.Contains(cursor))
            DrawRing("cursor", cursor);
    }
    private static readonly Vector2 RingFoot = new(16, 31);

    // Selection is a player-facing reticle, not another piece of paving. The same
    // contact as the drawn actor anchors it even on a tile spanning two elevations.
    private void DrawRing(string role, BoardCell cell)
    {
        var drawing = _resources!.Ring(role);
        if (!_resources.UprightRings)
        {
            DrawDecoration(this, drawing, ContactRingOffset(cell));
            return;
        }
        var anchor = _projection!.CellContact(new(cell.X, cell.Y));
        var rect = new Rect2(anchor - RingFoot + drawing.Bounds.Position, drawing.Bounds.Size);
        DrawTextureRect(drawing.Texture, rect, false, new Color(1, 1, 1, drawing.Opacity));
    }

    internal Vector2 ContactRingOffset(BoardCell cell) =>
        _projection!.LogicalCellContact(new(cell.X, cell.Y)) - RingFoot;

    private void DrawDecoration(Node2D canvas, BoardDecorations.Drawing drawing, Vector2 offset)
    {
        if (_projection is not null)
            BoardDecorations.DrawProjected(canvas, drawing, [offset],
                canvas == this ? _projection.DepthPatches : _rangePatches[canvas.ZIndex]);
    }
}
