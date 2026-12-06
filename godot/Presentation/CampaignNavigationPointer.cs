#nullable enable
using Empire.Core.Geometry;
using Empire.Presentation.Tactical;
using Godot;

namespace Empire.Presentation;

/// <summary>Test-only points on the mounted visible presentation, never a hidden compatibility board.</summary>
internal static class CampaignNavigationPointer
{
    internal static Vector2? Find(BattleScreen screen, TacticalHit expected)
    {
        var map = (Control)screen.FindChild("MapArea", true, false);
        // A point must pass the mounted renderer's real picking implementation.
        // Both presentations accept the canonical hit, never an invented cell center.
        Vector2 center;
        System.Func<Vector2, TacticalHit?> pick;
        if (screen.FindChild("MiniaturePresentation", true, false) is MiniatureBoardView miniature && miniature.IsVisibleInTree())
        {
            center = map.GetGlobalTransformWithCanvas() * miniature.Camera.UnprojectPosition(miniature.Geometry.Contact(expected.Cell)
                + Vector3.Up * (expected.Kind == TacticalHitKind.Unit ? .55f : .025f));
            var inverse = map.GetGlobalTransformWithCanvas().AffineInverse();
            pick = global => miniature.Pick(inverse * global);
        }
        else
        {
            var board = screen.Board;
            var cell = new Coord(expected.Cell.X, expected.Cell.Y);
            var point = expected.Kind == TacticalHitKind.Unit
                ? board.Projection.CellContact(cell) - Vector2.Down * 22
                : board.Projection.CellCenter(cell);
            var transform = board.GetGlobalTransformWithCanvas();
            center = transform * point;
            var inverse = transform.AffineInverse();
            pick = global => board.Pick(inverse * global);
        }
        var extent = expected.Kind == TacticalHitKind.Unit ? 32 : 8;
        for (var radius = 0; radius <= extent; radius++)
            for (var y = -radius; y <= radius; y++)
                for (var x = -radius; x <= radius; x++)
                {
                    if (System.Math.Max(System.Math.Abs(x), System.Math.Abs(y)) != radius)
                        continue;
                    var global = center + new Vector2(x, y);
                    if (map.GetGlobalRect().HasPoint(global) && pick(global) == expected)
                        return global;
                }
        return null;
    }
}
