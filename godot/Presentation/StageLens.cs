#nullable enable
using System;
using Godot;

namespace Empire.Presentation;

/// <summary>A scene opt-in, world-only focus pass. Never reads gameplay state or receives input.</summary>
internal partial class StageLens : ColorRect
{
    // The first pass has 12 units. Disable defocus instead of dropping a unit
    // from protection if a future encounter exceeds the shader's uniform budget.
    private readonly Vector2[] _positions = new Vector2[16];
    private int _count = -1;
    private float _scale;
    private Vector4 _actionFrame;

    public StageLens()
    {
        Name = "StageLens";
        ZIndex = 2990;
        MouseFilter = MouseFilterEnum.Ignore;
        Visible = false;
    }

    internal void Configure(string? path)
    {
        _count = -1;
        Material = path is null ? null : new ShaderMaterial
        {
            Shader = GD.Load<Shader>(path) ?? throw new InvalidOperationException($"Stage lens is unavailable: {path}")
        };
        Visible = Material is not null;
    }

    internal void Focus(BoardView board, Vector2? landing, Vector2? target)
    {
        if (Material is not ShaderMaterial lens) return;
        var count = 0;
        var changed = false;
        foreach (var actor in board.ProjectedActors)
        {
            if (!actor.Visible) continue;
            if (count == _positions.Length)
            {
                Visible = false;
                return;
            }
            var position = actor.GetGlobalTransformWithCanvas().Origin;
            if (_positions[count] != position)
            {
                _positions[count] = position;
                changed = true;
            }
            count++;
        }
        Visible = count > 0;
        var plane = board.GetGlobalTransformWithCanvas();
        var scale = plane.X.Length();
        var outside = new Vector2(-100000f, -100000f);
        var land = landing is { } foot ? plane * foot : outside;
        var aim = target is { } strike ? plane * strike : outside;
        var actionFrame = new Vector4(land.X, land.Y, aim.X, aim.Y);
        if (count != _count || changed || _scale != scale || _actionFrame != actionFrame)
        {
            lens.SetShaderParameter("stage_scale", Math.Max(.5f, scale));
            lens.SetShaderParameter("subjects", _positions);
            lens.SetShaderParameter("subject_count", count);
            lens.SetShaderParameter("action_frame", actionFrame);
            _actionFrame = actionFrame;
            _scale = scale;
            _count = count;
        }
    }
}
