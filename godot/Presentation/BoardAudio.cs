#nullable enable
using Godot;

namespace Empire.Presentation;

/// <summary>Bound once with the stage, never with a reconstructed battle snapshot.</summary>
internal sealed class BoardAudio
{
    private readonly AudioStreamPlayer wick;
    private readonly AudioStreamPlayer cloth;
    private readonly AudioStreamPlayer impact;
    private readonly AudioStreamPlayer recovery;
    private readonly AudioStreamPlayer river;
    private readonly float riverGain;
    private bool activeField;

    private BoardAudio(Node stage)
    {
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

    internal static BoardAudio? Mount(Node parent, string? path)
    {
        if (path is null) return null;
        var scene = GD.Load<PackedScene>(path)
            ?? throw new InvalidOperationException($"Missing battle audio scene: {path}");
        var stage = scene.Instantiate();
        parent.AddChild(stage);
        return new BoardAudio(stage);
    }

    internal void Kindle() => wick.Play();
    internal void LowerBow() => cloth.Play();
    internal void PositiveImpact(bool healing) => (healing ? recovery : impact).Play();

    internal void PresentActiveField(bool active) => activeField = active;

    internal void AdvanceField(bool visible, double seconds)
    {
        var target = activeField && visible ? riverGain : 0;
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

    internal void EndField() => river.Stop();

    internal void CancelAction()
    {
        wick.Stop();
        cloth.Stop();
        impact.Stop();
        recovery.Stop();
    }
}
