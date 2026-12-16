using Godot;

namespace Empire.Presentation;

/// <summary>Geometry and textures can be prepared while active. Instance uniform ownership cannot overlap fields.</summary>
internal sealed class FieldShaderBindings
{
    private sealed record Binding(ShaderMaterial Material, StringName First, Variant FirstValue, StringName Second, Variant SecondValue)
    {
        public void Attach(Sprite2D sprite)
        {
            if (sprite.Material != Material)
                sprite.Material = Material;
            sprite.SetInstanceShaderParameter(First, FirstValue);
            sprite.SetInstanceShaderParameter(Second, SecondValue);
        }
    }

    private Dictionary<Sprite2D, Binding>? staged;
    internal bool Used { get; private set; }
    internal bool HasStagedBindings => staged is { Count: > 0 };

    internal void Stage()
    {
        if (Used || staged is not null)
            throw new InvalidOperationException("Stage instance bindings before preparing the field.");
        staged = new(ReferenceEqualityComparer.Instance);
    }

    internal void Bind(Sprite2D sprite, ShaderMaterial material, StringName first, Variant firstValue, StringName second, Variant secondValue)
    {
        Used = true;
        var binding = new Binding(material, first, firstValue, second, secondValue);
        if (staged is { } pending)
            pending[sprite] = binding;
        else
            binding.Attach(sprite);
    }

    internal void Attach()
    {
        var pending = staged;
        staged = null;
        if (pending is null)
            return;
        foreach (var (sprite, binding) in pending)
            if (GodotObject.IsInstanceValid(sprite) && !sprite.IsQueuedForDeletion() && sprite.IsInsideTree())
                binding.Attach(sprite);
    }
}
