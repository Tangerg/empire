using System.Text.Json;
using System.Text.Json.Nodes;
using Empire.Core.Determinism;
using Empire.Core.Geometry;
using Empire.Core.References;
using Empire.Core.Registries;
using Empire.Core.Scenario;
using Empire.Core.State;
using Empire.Core.Tactics;
using static Empire.Core.State.StateJson;
using static Empire.Core.Lifecycle.TurnOrderSystem;

namespace Empire.Core.Objectives;

public sealed record ObjectiveRules(ReadOnlyContent Content, ScenarioConditionHandlerRegistry ScenarioConditions);

public sealed class ObjectiveAssessment
{
    public string Outcome
    {
        get;
    }
    public JsonElement Facts
    {
        get;
    }

    public ObjectiveAssessment(string outcome, JsonObject facts)
    {
        if (outcome is not ("pending" or "success" or "failure"))
            throw new DomainInvariantException($"Unknown objective outcome '{outcome}'.");
        Outcome = outcome;
        Facts = EcmaJson.ToElement(facts);
    }
}

/// <summary>Detached immutable projection; only the handler computes progress facts.</summary>
public sealed class ObjectiveProgress
{
    public string Id
    {
        get;
    }
    public string Kind
    {
        get;
    }
    public string Status
    {
        get;
    }
    public string Role
    {
        get;
    }
    public JsonElement Definition
    {
        get;
    }
    public JsonElement Facts
    {
        get;
    }
    public IReadOnlyList<ObjectiveProgress> Children
    {
        get;
    }

    public IReadOnlyList<Coord> TargetCells
    {
        get;
    }

    public IReadOnlyList<Coord> VisibleUnitTargetCells
    {
        get;
    }

    internal ObjectiveProgress(JsonObject objective, string status, string role, JsonElement facts, IEnumerable<ObjectiveProgress> children,
        IEnumerable<Coord> targetCells, IEnumerable<Coord> visibleUnitTargetCells)
    {
        Id = Text(objective, "id");
        Kind = Text(objective, "type");
        Status = status;
        Role = role;
        Definition = EcmaJson.ToElement(objective);
        Facts = facts.Clone();
        Children = System.Array.AsReadOnly(children.ToArray());
        TargetCells = System.Array.AsReadOnly(targetCells.ToArray());
        VisibleUnitTargetCells = System.Array.AsReadOnly(visibleUnitTargetCells.ToArray());
    }
}

public sealed class ObjectiveEvaluationContext(ObjectiveRules rules, JsonObject state, int owner, ObjectiveHandlerRegistry handlers)
{
    public ObjectiveRules Rules { get; } = rules;
    public JsonObject State { get; } = state;
    public int Owner { get; } = owner;
    public ObjectiveHandlerRegistry Handlers { get; } = handlers;
    public ReadOnlyContent Content => Rules.Content;
    public ScenarioConditionHandlerRegistry ScenarioConditions => Rules.ScenarioConditions;
    public string Status(JsonObject objective) => ObjectiveHandlerRegistry.Status(State, Owner, objective);
    public string Outcome(JsonObject objective) => Handlers.Evaluate(Rules, State, Owner, objective);
}

public sealed record ObjectiveHandler(string Kind, Func<ObjectiveEvaluationContext, JsonObject, ObjectiveAssessment> Assess)
{
    public string Role { get; init; } = "primary";
    public string Refresh { get; init; } = "self";
    public Func<ObjectiveEvaluationContext, JsonObject, IReadOnlyList<Coord>>? TargetCells
    {
        get; init;
    }
    public Func<ObjectiveEvaluationContext, JsonObject, IReadOnlyList<int>>? TargetUnitIds
    {
        get; init;
    }
    public Func<JsonObject, IReadOnlyList<JsonObject>>? Children
    {
        get; init;
    }
    public Func<JsonObject, PayloadReferences>? References
    {
        get; init;
    }
}

public sealed class ObjectiveHandlerRegistry() : KeyedRegistry<ObjectiveHandler, ObjectiveHandlerRegistry>("objective handler"), IRuleTreeRegistry
{
    protected override string KeyOf(ObjectiveHandler handler) => handler.Kind;
    public ObjectiveHandlerRegistry Clone() => CopyInto(new ObjectiveHandlerRegistry());
    public string Role(JsonObject objective) => Get(Text(objective, "type")).Role;
    public string RefreshMode(JsonObject objective) => Get(Text(objective, "type")).Refresh;
    public IReadOnlyList<JsonObject> Children(JsonObject objective) => Get(Text(objective, "type")).Children?.Invoke(objective) ?? [];
    public PayloadReferences References(JsonObject objective)
    {
        var references = TryGet(Text(objective, "type"))?.References?.Invoke(objective) ?? new();
        return objective.ContainsKey("label") ? references.Fault("Objective labels belong to presentation metadata, not gameplay definitions.") : references;
    }
    public ObjectiveAssessment Assess(ObjectiveRules rules, JsonObject state, int owner, JsonObject objective) => Status(state, owner, objective) switch
    {
        "completed" => new("success", new()),
        "failed" => new("failure", new()),
        "inactive" or "cancelled" => new("pending", new()),
        "active" => Get(Text(objective, "type")).Assess(new(rules, state, owner, this), objective),
        var status => throw new DomainInvariantException($"Unknown objective status '{status}'."),
    };
    public string Evaluate(ObjectiveRules rules, JsonObject state, int owner, JsonObject objective) => Assess(rules, state, owner, objective).Outcome;
    public ObjectiveProgress Project(ObjectiveRules rules, JsonObject state, int owner, JsonObject objective,
        IReadOnlySet<int>? visibleUnitIds = null)
    {
        var handler = Get(Text(objective, "type"));
        var status = Status(state, owner, objective);
        var context = new ObjectiveEvaluationContext(rules, state, owner, this);
        if (visibleUnitIds is not null && (status != "active" || IsHidden(state, owner, objective) || Text(state, "phase") != "playing"))
            visibleUnitIds = null;

        var unitCells = visibleUnitIds is { Count: > 0 } && handler.TargetUnitIds is { } targets
            ? targets(context, objective).Where(visibleUnitIds.Contains).Select(id => TacticalQueries.Position(TacticalQueries.RequireUnit(state, id)))
            : [];
        return new(objective, status, handler.Role, Assess(rules, state, owner, objective).Facts,
            Children(objective).Select(child => Project(rules, state, owner, child, visibleUnitIds)),
            status == "active" ? handler.TargetCells?.Invoke(context, objective) ?? [] : [],
            unitCells);
    }

    public static string Status(JsonObject state, int owner, JsonObject objective) =>
        RuntimeState(state, owner, objective) is { } runtime ? Text(runtime, "status") : "active";

    internal static bool IsHidden(JsonObject state, int owner, JsonObject objective) =>
        IsTrue(RuntimeState(state, owner, objective)?["hidden"]);

    private static JsonObject? RuntimeState(JsonObject state, int owner, JsonObject objective) => objective["id"] is { } id
        ? Object(Player(state, owner)["objectiveStates"], "objective states")[Text(id, "objective id")] as JsonObject : null;
}
