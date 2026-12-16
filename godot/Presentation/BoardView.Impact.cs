#nullable enable
using System;
using System.Linq;
using System.Globalization;
using System.Threading.Tasks;
using Godot;

namespace Empire.Presentation;

public partial class BoardView
{
    private sealed record ImpactVisual(Node2D Node, Action<double> Sample);
    private static double ImpactDuration(bool healing) => healing ? 500.0 : 420.0;

    private ImpactVisual CreateImpactVisual(Playback playback, Vector2 at, double amount, bool healing, string? topic, Node2D? recipient)
    {
        var effect = new Node2D { Name = healing ? "Heal" : "Hit", Position = at };
        try
        {
            playback.Effects.AddChild(effect);
            var designed = _scene?.BattleArt;
            RuntimeAsset? art = topic is null || designed is not null ? null : _assets!.ResolveEffect(topic);
            Sprite2D? sprite = art is null ? null : _assets!.CreateSpriteAtFrame(art, 0);
            if (sprite is not null)
            {
                sprite.Name = "Strip";
                sprite.SetMeta("frame", 0);
                effect.AddChild(sprite);
            }
            var cartoon = _scene?.CartoonGroundPath is not null;
            Sprite2D? authored = null;
            if (designed is not null)
            {
                authored = new Sprite2D
                {
                    Name = "AuthoredImpactArt",
                    Texture = GD.Load<Texture2D>(healing ? designed.Healing : designed.Impact)
                        ?? throw new InvalidOperationException("The configured clip has no authored impact artwork."),
                    Position = new(0, healing ? -8 : -12), TextureFilter = TextureFilterEnum.Nearest
                };
                if (healing && recipient is not null)
                {
                    // The authored motes are in the scene; the numeric receipt stays
                    // above it. A nearer unit or wall can occlude only the motes.
                    authored.ZAsRelative = false;
                    authored.ZIndex = recipient.ZIndex;
                }
                effect.AddChild(authored);
            }
            HealingAura? aura = null;
            if (healing && authored is null)
            {
                aura = new HealingAura { Name = "Aura", Painted = cartoon };
                effect.AddChild(aura);
            }
            var amountText = (healing ? "+" : "-") + amount.ToString(CultureInfo.InvariantCulture);
            var fixedPixels = designed?.ImpactNumberPixels;
            var baseline = healing ? -34 : -36;
            var number = NumberLabel(amountText, healing ? new Color("#eaffee") : Colors.White,
                fixedPixels is not null
                    ? healing ? new Color("#123424") : new Color("#40221c")
                    : healing ? new Color("#1c5c33") : new Color("#7a1208"),
                baseline, fixedPixels ?? 18);
            effect.AddChild(number);
            if (fixedPixels is not null)
            {
                // Keep glyph rasterization at the final screen size while the
                // floating feedback still follows the recipient's world contact.
                var fontScale = effect.GetGlobalTransformWithCanvas().X.Length();
                if (!float.IsFinite(fontScale) || fontScale <= 0)
                    throw new InvalidOperationException("An impact label requires a live canvas scale.");
                number.Scale = Vector2.One / fontScale;
                number.Position = new Vector2(0, baseline) + (number.Position - new Vector2(0, baseline)) / fontScale;
                number.TextureFilter = TextureFilterEnum.Linear;
            }
            var origin = number.Position;
            ImpactPulse? pulse = null;
            Polygon2D? burst = null;
            if (!healing && authored is null)
            {
                pulse = new ImpactPulse { Name = "Pulse", Position = new Vector2(0, -12), Painted = cartoon };
                effect.AddChild(pulse);
                effect.MoveChild(pulse, 0);
                burst = new Polygon2D
                {
                    Name = "Burst",
                    Position = new Vector2(0, -12),
                    Color = new Color("#fff0ce"),
                    Polygon = Enumerable.Range(0, 8).Select(index =>
                        Vector2.FromAngle(index * Mathf.Tau / 8 - Mathf.Pi / 4) * (index % 2 == 0 ? 15 : 3)).ToArray()
                };
                effect.AddChild(burst);
                effect.MoveChild(burst, sprite is null ? 1 : 2);
            }
            var duration = ImpactDuration(healing);
            return new ImpactVisual(effect, t =>
            {
                if (sprite is not null)
                    SetFrame(sprite, art!, StripFrame(art!, t * duration));
                aura?.Sample(t);
                pulse?.Sample(t);
                if (authored is not null)
                {
                    authored.Scale = Vector2.One * (.45f + (float)t * .24f);
                    authored.Modulate = new Color(1, 1, 1, healing ? Mathf.Sin(Mathf.Pi * (float)t) : (float)(1 - t));
                }
                number.Position = origin + new Vector2(0, (float)(-(healing ? 16 : 14) * t));
                var fade = Math.Max(0, (t - .5) * 2);
                number.Modulate = new Color(1, 1, 1, (float)(1 - fade * fade));
                if (burst is not null)
                {
                    var strike = Math.Min(1, t / .28);
                    burst.Scale = Vector2.One * (float)(0.7 + strike * .65);
                    burst.Modulate = new Color(1, 1, 1, (float)(0.9 * (1 - strike)));
                }
            });
        }
        catch { RemoveEffect(effect); throw; }
    }

    private void PlayStrikeOnFirstFieldFrame(Playback playback, Node2D effect, BoardAudio audio)
    {
        var pending = true;
        void Cancel()
        {
            if (!pending)
                return;
            pending = false;
            RenderingServer.Singleton.FramePostDraw -= AfterFrame;
            effect.TreeExiting -= Cancel;
        }
        void AfterFrame()
        {
            if (!pending)
                return;
            Cancel();
            if (ReferenceEquals(_playback, playback) && ReferenceEquals(_audio, audio)
                && IsInstanceValid(effect) && effect.IsInsideTree() && effect.IsVisibleInTree() && effect.CanProcess())
                audio.PositiveImpact(false);
        }
        // The action and impact animation never wait for sound.
        effect.TreeExiting += Cancel;
        RenderingServer.Singleton.FramePostDraw += AfterFrame;
    }


    private async Task<bool> AnimateImpact(Playback playback, Vector2 at, double amount, bool healing, bool fatal, string? topic,
        Node2D? recipient = null)
    {
        var reaction = !healing && amount > 0 && recipient is not null ? PrepareActorPose(recipient, "hit") : null;
        var impact = CreateImpactVisual(playback, at, amount, healing, topic, recipient);
        var impactDuration = ImpactDuration(healing);
        var duration = Math.Max(impactDuration, reaction?.Clip.Length ?? 0);
        var reactionComplete = false;
        void Sample(double elapsed)
        {
            if (elapsed < impactDuration)
                impact.Sample(elapsed / impactDuration);
            else
                RemoveEffect(impact.Node);
            if (reaction is null || reactionComplete)
                return;
            if (elapsed < reaction.Clip.Length)
                reaction.Sample(elapsed);
            else
            {
                ResumeIdle(recipient!);
                reactionComplete = true;
            }
        }
        try
        {
            Sample(0);
            if (amount > 0 && _audio is { } audio)
            {
                if (healing)
                    audio.PositiveImpact(true);
                else
                    PlayStrikeOnFirstFieldFrame(playback, impact.Node, audio);
            }
            if (!await playback.Clock.TweenAsync(duration, t => Sample(t * duration)))
                return false;
        }
        finally { RemoveEffect(impact.Node); }
        return !fatal || await playback.Clock.WaitAsync(40);
    }
}
