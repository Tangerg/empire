using System.Text.Json.Nodes;

namespace Empire.Core.State;

/// <summary>The durability rule shared by attack projection and live structure damage.</summary>
internal static class StructureHealth
{
    internal readonly record struct Impact(double Amount, double HpAfter)
    {
        internal bool Destroyed => HpAfter <= 0;
    }

    internal static Impact ProjectDamage(JsonObject structure, JsonObject definition, double raw)
    {
        var hp = StateJson.Number(structure, "hp", 0);
        if (hp <= 0)
            return new(0, 0);
        if (!double.IsFinite(raw) || raw < 0)
            throw new DomainInvariantException($"structure damage must be non-negative, got {raw}");
        var amount = Math.Min(hp, Math.Max(1, StateJson.Round(raw * (1 - StateJson.Number(definition, "defense", 0)))));
        return new(amount, hp - amount);
    }
}
