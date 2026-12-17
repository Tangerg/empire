using System.Text.Json.Nodes;
using static Empire.Core.State.StateJson;

namespace Empire.Core.State;

/// <summary>Owns pending cast admission, timing and removal on the battle draft.</summary>
internal static class PendingCastSchedule
{
    private static JsonArray Queue(JsonObject state) => Array(state["pendingCasts"], "pendingCasts");
    private static IEnumerable<JsonObject> Entries(JsonObject state) => Objects(Queue(state), "pendingCasts");

    internal static bool ContainsCaster(JsonObject state, int unitId) =>
        Entries(state).Any(cast => Integer(cast, "caster") == unitId);

    internal static bool TrySchedule(JsonObject state, JsonObject cast)
    {
        if (ContainsCaster(state, Integer(cast, "caster")))
            return false;
        Queue(state).Add(cast);
        return true;
    }

    internal static JsonObject? TakeCaster(JsonObject state, int unitId)
    {
        var cast = Entries(state).FirstOrDefault(value => Integer(value, "caster") == unitId);
        if (cast is not null)
            Queue(state).Remove(cast);
        return cast;
    }

    internal static bool HasDue(JsonObject state) => Due(state).Any();

    private static IEnumerable<JsonObject> Due(JsonObject state) => Entries(state)
        .Where(cast => Number(cast["resolveAt"], "resolveAt") <= Number(state["actorTurns"], "actorTurns"));

    internal static IReadOnlyList<JsonObject> TakeDue(JsonObject state)
    {
        foreach (var cast in Entries(state))
        {
            var declared = Number(cast["declaredAt"], "declaredAt");
            var resolves = Number(cast["resolveAt"], "resolveAt");
            if (resolves <= declared)
                throw new DomainInvariantException($"a cast must resolve after it is declared, got {declared} -> {resolves}");
        }
        var due = Due(state).OrderBy(cast => Number(cast["declaredAt"], "declaredAt")).ToArray();
        foreach (var cast in due)
            Queue(state).Remove(cast);
        return due;
    }
}
