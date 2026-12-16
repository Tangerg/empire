using System.Text.Json.Nodes;
using Empire.Core.Geometry;
using Empire.Localization;

namespace Empire.Presentation.Feedback;

/// <summary>Read-only instructions for an existing one-shot zone trigger, never an objective or state owner.</summary>
public sealed record ScenarioHintProjection(string Trigger, string Title, string Instruction, string Completed,
    bool IsCompleted, IReadOnlyList<Coord> Cells, string? WaitLabel = null, string? ArrivalInstruction = null, string? Outcome = null);

public sealed partial class BattleTextDocument
{
    private sealed record ObservedActorArrival(TextEntry Present, TextEntry Departed);

    private sealed record ScenarioHintEntry(string Trigger, int Owner,
        TextEntry Title, TextEntry Instruction, TextEntry Completed, TextEntry? WaitLabel, TextEntry? ArrivalInstruction,
        ObservedActorArrival? ArrivalWithObservedActor, string? OutcomeTrigger, string? OutcomeSignal);

    private enum OutcomeActorObservation
    {
        Unknown,
        Present,
        Departed
    }

    private static IReadOnlyList<ScenarioHintEntry> ParseScenarioHints(JsonNode? raw, JsonObject level)
    {
        var result = new List<ScenarioHintEntry>();
        var declared = new HashSet<string>(StringComparer.Ordinal);
        var scenario = Object(level["scenario"], "scenario hint source");
        var triggers = Array(scenario["triggers"], "scenario hint triggers").OfType<JsonObject>().ToArray();
        var zones = Array(scenario["zones"], "scenario hint zones").OfType<JsonObject>().ToArray();
        foreach (var item in Array(raw, "scenario hints"))
        {
            var fields = Properties(item, "scenario hint");
            var waitLabel = fields.Remove("waitLabel", out var wait)
                ? Entry(wait, "arrival command label", allowGenerated: false) : null;
            var arrival = fields.Remove("arrivalInstruction", out var detail)
                ? Entry(detail, "arrival instruction", allowGenerated: false) : null;
            var outcomeTrigger = fields.Remove("outcomeTrigger", out var outcome)
                ? RequiredString(outcome, "outcome trigger") : null;
            ObservedActorArrival? arrivalWithObservedActor = null;
            if (fields.Remove("arrivalWithObservedActor", out var observedArrival))
            {
                if (arrival is null || outcomeTrigger is null)
                    throw new LocalizationException("Observed arrival text requires an outcome trigger and neutral arrival text.");
                var variants = Fields(observedArrival, "observed arrival text", "present", "departed");
                arrivalWithObservedActor = new(Entry(variants["present"], "present outcome actor arrival", allowGenerated: false),
                    Entry(variants["departed"], "departed outcome actor arrival", allowGenerated: false));
            }
            string? outcomeSignal = null;
            if (outcomeTrigger is not null)
            {
                var followUp = triggers.SingleOrDefault(value => RequiredString(value["id"], "trigger id") == outcomeTrigger);
                var emitted = followUp?["effects"]?.AsArray().OfType<JsonObject>()
                    .Where(effect => RequiredString(effect["type"], "effect type") == "emitSignal")
                    .ToArray();
                if (followUp is null || followUp["repeat"] is not null || emitted is not { Length: 1 })
                    throw new LocalizationException($"Outcome trigger '{outcomeTrigger}' must emit exactly one signal and fire at most once.");
                outcomeSignal = RequiredString(emitted[0]["signal"], "outcome signal");
            }
            RequireSameKeys(new[] { "trigger", "zone", "owner", "title", "instruction", "completed" }, fields.Keys, "scenario hint");
            var triggerId = RequiredString(fields["trigger"], "scenario hint trigger");
            var zoneId = RequiredString(fields["zone"], "scenario hint zone");
            var owner = Integer(fields["owner"], "scenario hint owner");
            if (!declared.Add(triggerId))
                throw new LocalizationException($"Duplicate scenario hint trigger '{triggerId}'.");
            var trigger = triggers.SingleOrDefault(value => RequiredString(value["id"], "trigger id") == triggerId)
                ?? throw new LocalizationException($"Unknown scenario hint trigger '{triggerId}'.");
            var condition = Object(trigger["condition"], "scenario hint condition");
            if (RequiredString(trigger["timing"], "trigger timing") != "afterAction"
                || RequiredString(condition["type"], "trigger condition") != "unitInZone"
                || RequiredString(condition["zone"], "trigger zone") != zoneId
                || Integer(condition["owner"], "trigger owner") != owner
                || trigger["repeat"] is not null)
                throw new LocalizationException("Scenario hints require a matching one-shot afterAction unitInZone trigger.");
            var zone = zones.SingleOrDefault(value => RequiredString(value["id"], "zone id") == zoneId)
                ?? throw new LocalizationException($"Unknown scenario hint zone '{zoneId}'.");
            if (Array(zone["cells"], "hint zone cells").Count == 0
                || !Array(level["players"], "hint players").OfType<JsonObject>().Any(player => Integer(player["id"], "player id") == owner))
                throw new LocalizationException("Scenario hints require a nonempty zone and an existing owner.");
            result.Add(new(triggerId, owner,
                Entry(fields["title"], "hint title", allowGenerated: false),
                Entry(fields["instruction"], "hint instruction", allowGenerated: false),
                Entry(fields["completed"], "hint completed", allowGenerated: false), waitLabel, arrival, arrivalWithObservedActor,
                outcomeTrigger, outcomeSignal));
        }
        return result.AsReadOnly();
    }

    internal IReadOnlyList<ScenarioHintProjection> ScenarioHints(GameText text, JsonObject state, int viewer, IReadOnlySet<int>? visibleUnitIds)
    {
        var levelId = RequiredString(state["levelId"], "level id");
        var hints = Level(levelId).ScenarioHints.Where(hint => hint.Owner == viewer).ToArray();
        if (hints.Length == 0)
            return System.Array.Empty<ScenarioHintProjection>();
        var scenario = Object(state["scenario"], "scenario hint state");
        var projected = new List<ScenarioHintProjection>();
        foreach (var hint in hints)
        {
            if (ZoneStop.Read(scenario, hint.Trigger) is not { } stop || stop.Owner != viewer) continue;
            var outcome = stop.Fired && hint is { OutcomeTrigger: { } trigger, OutcomeSignal: { } signal }
                && ZoneStop.HasFired(scenario, trigger) ? SignalName(text, levelId, signal) : null;
            var arrival = hint.ArrivalInstruction;
            if (!stop.Fired && visibleUnitIds is not null && hint is { ArrivalWithObservedActor: { } variants, OutcomeTrigger: { } outcomeId })
                arrival = ObserveOutcomeActor(state, scenario, outcomeId, visibleUnitIds) switch
                {
                    OutcomeActorObservation.Present => variants.Present,
                    OutcomeActorObservation.Departed => variants.Departed,
                    _ => arrival
                };
            projected.Add(new(hint.Trigger, hint.Title.Resolve(text)!, hint.Instruction.Resolve(text)!,
                hint.Completed.Resolve(text)!, stop.Fired, stop.Cells, hint.WaitLabel?.Resolve(text),
                arrival?.Resolve(text), outcome));
        }
        return projected.AsReadOnly();
    }

    private static OutcomeActorObservation ObserveOutcomeActor(JsonObject state, JsonObject scenario, string outcomeId, IReadOnlySet<int> visible)
    {
        if (state["phase"]?.GetValue<string>() != "playing")
            return OutcomeActorObservation.Unknown;

        var outcome = scenario["triggers"]!.AsArray().OfType<JsonObject>().SingleOrDefault(trigger => trigger["id"]!.GetValue<string>() == outcomeId);
        var surrender = outcome?["effects"]?.AsArray().OfType<JsonObject>()
            .Where(effect => effect["type"]!.GetValue<string>() == "surrenderUnits").ToArray();
        // This hint describes a particular actor, not a prediction for arbitrary rules or multi-unit selectors.
        if (surrender is not [var effect] || effect["selector"] is not JsonObject { Count: 2 } selector
            || selector["keys"] is not JsonArray { Count: 1 } keys || keys[0]?.GetValue<string>() is not { } key
            || selector["owner"] is not JsonValue ownerValue || !ownerValue.TryGetValue<int>(out var owner))
            return OutcomeActorObservation.Unknown;

        bool KeyMatches(JsonObject? unit) => unit?["key"]?.GetValue<string>() == key;
        bool OwnerMatches(JsonObject unit) => unit["owner"]?.GetValue<int>() == owner;
        var actor = state["units"]!.AsArray().OfType<JsonObject>().SingleOrDefault(KeyMatches);
        if (actor is not null)
            return OwnerMatches(actor) && visible.Contains(actor["id"]!.GetValue<int>())
                ? OutcomeActorObservation.Present : OutcomeActorObservation.Unknown;
        if (state["embarkedUnits"]!.AsArray().OfType<JsonObject>().Any(entry => KeyMatches(entry["unit"] as JsonObject)))
            return OutcomeActorObservation.Unknown;

        // A marker identifies a public departure on an open board. Current fog cannot establish what the player saw when it happened.
        if (state["rules"]?["fog"]?.GetValue<bool>() == true)
            return OutcomeActorObservation.Unknown;
        return state["markers"]!.AsArray().OfType<JsonObject>()
            .Any(marker => marker["fallenUnit"] is JsonObject departed && KeyMatches(departed) && OwnerMatches(departed))
            ? OutcomeActorObservation.Departed : OutcomeActorObservation.Unknown;
    }
}

/// <summary>One view of a real, one-shot stop. A level identifier alone says nothing
/// about which triggers are on the current board. A missing zone on a present trigger
/// is invalid data, not permission to point at an invented destination.</summary>
internal sealed record ZoneStop(int Owner, IReadOnlyList<Coord> Cells, bool Fired, IReadOnlyList<string> Signals)
{
    internal static bool HasFired(JsonObject scenario, string triggerId) =>
        scenario["firedTriggerIds"]!.AsArray().Any(id => id!.GetValue<string>() == triggerId);

    internal static ZoneStop? Read(JsonObject scenario, string triggerId)
    {
        var trigger = scenario["triggers"]!.AsArray().OfType<JsonObject>()
            .SingleOrDefault(t => t["id"]!.GetValue<string>() == triggerId);
        if (trigger is null) return null;
        var condition = trigger["condition"]!.AsObject();
        if (trigger["timing"]!.GetValue<string>() != "afterAction" || trigger["repeat"] is not null
            || condition["type"]!.GetValue<string>() != "unitInZone")
            throw new InvalidOperationException($"'{triggerId}' is not a one-shot zone stop.");
        var zone = condition["zone"]!.GetValue<string>();
        if (scenario["zones"]![zone] is not JsonArray { Count: > 0 } cells)
            throw new InvalidOperationException($"Trigger '{triggerId}' has no cells for '{zone}'.");
        var positions = cells.Select(cell => new Coord(cell!["x"]!.GetValue<int>(), cell["y"]!.GetValue<int>()))
            .Distinct().ToArray();
        var signals = trigger["effects"]!.AsArray().OfType<JsonObject>()
            .Where(effect => effect["type"]!.GetValue<string>() == "emitSignal")
            .Select(effect => effect["signal"]!.GetValue<string>()).ToArray();
        return new(condition["owner"]!.GetValue<int>(), Array.AsReadOnly(positions),
            HasFired(scenario, triggerId), Array.AsReadOnly(signals));
    }
}
