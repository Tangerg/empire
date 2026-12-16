#nullable enable
using Godot;

namespace Empire.Presentation;

/// <summary>Bound once with the stage, never with a reconstructed battle snapshot.</summary>
internal sealed class BoardAudio
{
    private readonly Node2D field;
    private readonly AudioStreamPlayer wick;
    private readonly AudioStreamPlayer cloth;
    private readonly AudioStreamPlayer impact;
    private readonly AudioStreamPlayer recovery;
    private readonly AudioStreamPlayer river;
    private readonly float riverGain;
    private bool activeField;
    private bool fieldDrawn;
    private bool waitingForFieldFrame;

    private BoardAudio(Node2D field, Node stage)
    {
        this.field = field;
        AudioStreamPlayer Cue(string name) =>
            stage.GetNodeOrNull<AudioStreamPlayer>(name) is { Stream: not null } player ? player
                : throw new InvalidOperationException($"Missing sound '{name}' in {stage.SceneFilePath}.");

        wick = Cue("FerryWick");
        cloth = Cue("FerryCloth");
        impact = Cue("Impact");
        recovery = Cue("Recovery");
        river = Cue("River");
        if (river.Autoplay || river.Stream is not AudioStreamOggVorbis { Loop: true, LoopOffset: 0 })
            throw new InvalidOperationException("The river requires a loop that starts only with the active battlefield.");
        riverGain = river.VolumeLinear;
    }

    internal static BoardAudio? Mount(Node2D field, string? path)
    {
        if (path is null) return null;
        var scene = GD.Load<PackedScene>(path)
            ?? throw new InvalidOperationException($"Missing battle audio scene: {path}");
        var stage = scene.Instantiate();
        field.AddChild(stage);
        return new BoardAudio(field, stage);
    }

    internal void Kindle() => wick.Play();
    internal void LowerBow() => cloth.Play();
    internal void PositiveImpact(bool healing) => (healing ? recovery : impact).Play();

    internal void PresentActiveField(bool active) => activeField = active;

    internal void AdvanceField(bool visibleSurface, double seconds)
    {
        var drawable = activeField && visibleSurface;
        if (!drawable)
        {
            fieldDrawn = false;
            CancelFieldFrameObservation();
        }
        else if (!fieldDrawn && !waitingForFieldFrame && DisplayServer.GetName() != "headless")
        {
            // Being visible in the scene tree does not mean the field was drawn.
            waitingForFieldFrame = true;
            RenderingServer.Singleton.FramePostDraw += ObserveFieldFrame;
        }

        var target = drawable && fieldDrawn ? riverGain : 0;
        if (!river.Playing)
        {
            if (target == 0) return;
            river.VolumeLinear = 0;
            river.Play();
        }

        var fadeSeconds = target > 0 ? .45 : .18;
        river.VolumeLinear = Mathf.MoveToward(river.VolumeLinear, target, riverGain * (float)(seconds / fadeSeconds));
        if (target == 0 && river.VolumeLinear == 0)
            river.Stop();
    }

    private void ObserveFieldFrame()
    {
        CancelFieldFrameObservation();
        fieldDrawn = activeField && field.IsInsideTree() && field.IsVisibleInTree() && field.CanProcess();
    }

    private void CancelFieldFrameObservation()
    {
        if (!waitingForFieldFrame)
            return;
        RenderingServer.Singleton.FramePostDraw -= ObserveFieldFrame;
        waitingForFieldFrame = false;
    }

    internal void EndField()
    {
        CancelFieldFrameObservation();
        fieldDrawn = false;
        river.Stop();
    }

    internal void CancelAction()
    {
        wick.Stop();
        cloth.Stop();
        impact.Stop();
        recovery.Stop();
    }
}
