using System.Text.Json.Nodes;
using Empire.Core.Geometry;
using Empire.Localization;

namespace Empire.Presentation.Feedback;

/// <summary>Read-only instructions for an existing one-shot zone trigger, never an objective or state owner.</summary>
public sealed record ScenarioHintProjection(string Trigger, string Title, string Instruction, string Completed,
    bool IsCompleted, IReadOnlyList<Coord> Cells, string? WaitLabel = null, string? ArrivalInstruction = null, string? Outcome = null);

public sealed partial class BattleTextDocument
{
    private sealed record ScenarioHintEntry(string Trigger, int Owner,
        TextEntry Title, TextEntry Instruction, TextEntry Completed, TextEntry? WaitLabel, TextEntry? ArrivalInstruction, string? OutcomeTrigger, string? OutcomeSignal);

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
                Entry(fields["completed"], "hint completed", allowGenerated: false), waitLabel, arrival, outcomeTrigger, outcomeSignal));
        }
        return result.AsReadOnly();
    }

    internal IReadOnlyList<ScenarioHintProjection> ScenarioHints(GameText text, JsonObject state, int viewer)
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
            projected.Add(new(hint.Trigger, hint.Title.Resolve(text)!, hint.Instruction.Resolve(text)!,
                hint.Completed.Resolve(text)!, stop.Fired, stop.Cells, hint.WaitLabel?.Resolve(text),
                hint.ArrivalInstruction?.Resolve(text), outcome));
        }
        return projected.AsReadOnly();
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
