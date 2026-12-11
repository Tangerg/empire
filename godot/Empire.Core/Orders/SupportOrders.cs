using System.Text.Json;
using System.Text.Json.Nodes;
using Empire.Core.Combat;
using Empire.Core.Geometry;
using Empire.Core.Resources;
using Empire.Core.State;
using Empire.Core.Tactics;

namespace Empire.Core.Orders;

public sealed record TacticOption(
    string Id, IReadOnlyList<Coord> Targets, IReadOnlyList<BattleResources.Cost> Costs,
    string TargetMode, double Range, double Radius, IReadOnlyList<JsonElement> Effects);

/// <summary>Eligible allies and recipients whose status duration, presence or stacks would change in the current state.</summary>
public sealed record TacticPlan(TacticOption Tactic, Coord Target, IReadOnlyList<int> AlliedUnitIds,
    IReadOnlyList<int> ChangedUnitIds);

public sealed record CapturePlan(Coord Target, int Player, double Previous, double Contribution, double Required, double Progress)
{
    public bool Captured => Progress >= Required;
}

/// <summary>Commander orders and site capture, using shared account and effect writers.</summary>
public sealed record SupportOrderRules(
    ReadOnlyContent Content,
    GridRegistry Grids,
    BattleResources Resources,
    CombatEffects Effects);

public sealed class SupportOrders
{
    public static IReadOnlyList<string> SupportedTacticEffects { get; } = System.Array.AsReadOnly(new[] { "addStatus", "removeStatus" });
    private readonly StateContent content;
    private readonly GridRegistry grids;
    private readonly CombatEffects effects;
    private readonly BattleResources resources;

    public SupportOrders(SupportOrderRules rules)
    {
        content = rules.Content.Source;
        resources = rules.Resources;
        effects = rules.Effects;
        grids = rules.Grids;
    }

    private ITacticalGrid Grid(JsonObject state) => grids.Get(StateJson.Text(state["rules"]!["grid"], "grid"));
    private static Coord Position(JsonObject unit) => new(StateJson.Integer(unit, "x"), StateJson.Integer(unit, "y"));
    private static IEnumerable<JsonObject> Units(JsonObject state) => StateJson.Objects(state["units"], "units");
    private static JsonObject Player(JsonObject state, int id) => StateJson.Objects(state["players"], "players")
        .FirstOrDefault(player => StateJson.Integer(player, "id") == id)
        ?? throw new DomainInvariantException($"unknown player {id}");

    public IReadOnlyList<TacticOption> Tactics(JsonObject state, string commanderId)
    {
        var commander = StateJson.Objects(state["commanders"], "commanders")
            .FirstOrDefault(candidate => StateJson.Text(candidate, "id") == commanderId);
        if (commander is null || StateJson.Integer(commander, "owner") != StateJson.Integer(state, "currentPlayer"))
            return [];
        var leader = Units(state).FirstOrDefault(unit => StateJson.Integer(unit, "id") == StateJson.Integer(commander, "unitId"));
        if (leader is null)
            return [];
        var subject = new BattleResources.Subject("player", Player(state, StateJson.Integer(commander, "owner")));
        var used = StateJson.Array(commander["usedTactics"], "usedTactics");
        var result = new List<TacticOption>();
        foreach (var entry in StateJson.Array(commander["tactics"], "tactics"))
        {
            var id = StateJson.Text(entry, "tactic");
            if (used.Any(value => StateJson.Text(value, "used tactic") == id))
                continue;
            var tactic = content.Get("tactics", id);
            if (!resources.CanAfford(subject, StateJson.Array(tactic["costs"], "costs")))
                continue;
            var targets = new List<Coord>();
            if (StateJson.Text(tactic, "target") == "self")
                targets.Add(Position(leader));
            else
            {
                var map = StateJson.Object(state["map"], "map");
                for (var y = 0; y < StateJson.Integer(map, "height"); y++)
                    for (var x = 0; x < StateJson.Integer(map, "width"); x++)
                        if (Grid(state).Distance(Position(leader), new Coord(x, y)) <= StateJson.Number(tactic["range"], "range"))
                            targets.Add(new Coord(x, y));
            }
            result.Add(new TacticOption(id, targets.AsReadOnly(), BattleResources.CopyCosts(StateJson.Array(tactic["costs"], "costs")),
                StateJson.Text(tactic, "target"), StateJson.Number(tactic["range"], "range"), StateJson.Number(tactic["radius"], "radius"),
                Array.AsReadOnly(content.Read("tactics", id).GetProperty("effects").EnumerateArray().ToArray())));
        }
        return result.AsReadOnly();
    }

    public TacticPlan? PlanTactic(JsonObject state, string commanderId, string tacticId, Coord? requested)
    {
        var option = Tactics(state, commanderId).FirstOrDefault(candidate => candidate.Id == tacticId);
        if (option is null)
            return null;
        return PlanTacticTarget(state, option, requested, new());
    }

    public IEnumerable<TacticPlan> TacticPlans(JsonObject state, string commanderId)
    {
        foreach (var option in Tactics(state, commanderId))
        {
            var changes = new Dictionary<int, bool>();
            foreach (var target in option.Targets)
                yield return PlanTacticTarget(state, option, target, changes)
                    ?? throw new DomainInvariantException("A listed tactic target must have a plan.");
        }
    }

    private static Coord? ResolveTacticTarget(TacticOption option, Coord? requested)
    {
        var target = option.TargetMode == "self" ? option.Targets[0] : requested;
        return target is { } at && option.Targets.Contains(at) ? at : null;
    }

    private TacticPlan? PlanTacticTarget(JsonObject state, TacticOption option, Coord? requested, Dictionary<int, bool> changes)
    {
        if (ResolveTacticTarget(option, requested) is not { } at)
            return null;
        var allies = AffectedUnits(state, StateJson.Integer(state, "currentPlayer"), at, option.Radius);
        var eligible = new List<int>();
        var changed = new List<int>();
        foreach (var unit in allies)
        {
            var id = StateJson.Integer(unit, "id");
            eligible.Add(id);
            if (!changes.TryGetValue(id, out var willChange))
                changes.Add(id, willChange = ChangesStatuses(unit, option));
            if (willChange)
                changed.Add(id);
        }
        return new TacticPlan(option, at, eligible.AsReadOnly(), changed.AsReadOnly());
    }

    private bool ChangesStatuses(JsonObject unit, TacticOption option)
    {
        var projected = (JsonObject)unit.DeepClone();
        foreach (var effect in option.Effects)
            ApplyTacticEffect(projected, effect, null, null);
        // Attribution alone is not a newly active, extended, stacked or removed status.
        return !StatusFacts(unit).SequenceEqual(StatusFacts(projected));
    }

    private static IEnumerable<(string Id, double Remaining, double Stacks)> StatusFacts(JsonObject unit) =>
        StateJson.Objects(unit["statuses"], "statuses")
            .Select(status => (Id: StateJson.Text(status, "id"), Remaining: StateJson.Number(status, "remaining", 0),
                Stacks: StateJson.Number(status, "stacks", 1)))
            .OrderBy(status => status.Id, StringComparer.Ordinal);

    private void ApplyTacticEffect(JsonObject unit, JsonElement effect, int? sourceUnitId, Action<JsonObject>? emit)
    {
        var id = effect.GetProperty("status").GetString()!;
        switch (effect.GetProperty("type").GetString())
        {
            case "addStatus":
                effects.AddStatus(unit, id, effect.GetProperty("duration").GetDouble(), sourceUnitId, emit);
                break;
            case "removeStatus":
                effects.RemoveStatus(unit, id, emit);
                break;
            default:
                throw new DomainInvariantException("unsupported tactic effect");
        }
    }

    private JsonObject[] AffectedUnits(JsonObject state, int ownerId, Coord at, double radius) =>
        Units(state).Where(unit => TacticalQueries.AreAllies(state, StateJson.Integer(unit, "owner"), ownerId)
            && Grid(state).Distance(Position(unit), at) <= radius).ToArray();

    public void ExecuteTactic(JsonObject state, string commanderId, string tacticId, Coord? requested, Action<JsonObject> emit)
    {
        var commander = StateJson.Objects(state["commanders"], "commanders")
            .FirstOrDefault(candidate => StateJson.Text(candidate, "id") == commanderId)
            ?? throw new IllegalActionException(new ActionRefusal("support.commander_unknown", new()
            {
                ["commanderId"] = commanderId
            }));
        var ownerId = StateJson.Integer(commander, "owner");
        if (ownerId != StateJson.Integer(state, "currentPlayer"))
            throw new IllegalActionException(new ActionRefusal("support.commander_not_owner", new()
            {
                ["commanderId"] = commanderId
            }));
        var option = Tactics(state, commanderId).FirstOrDefault(candidate => candidate.Id == tacticId)
            ?? throw new IllegalActionException(new ActionRefusal("support.tactic_unavailable", new()
            {
                ["tacticId"] = tacticId
            }));
        var leader = Units(state).First(unit => StateJson.Integer(unit, "id") == StateJson.Integer(commander, "unitId"));
        var tactic = content.Get("tactics", tacticId);
        var target = ResolveTacticTarget(option, requested) ?? throw new IllegalActionException(new ActionRefusal("support.target_invalid", new()
        {
            ["tacticId"] = tacticId
        }));
        var owner = Player(state, ownerId);
        var subject = new BattleResources.Subject("player", owner);
        var spent = resources.SpendAll(subject, StateJson.Array(tactic["costs"], "costs"));
        StateJson.Array(commander["usedTactics"], "usedTactics").Add(tacticId);
        foreach (var cost in spent)
            resources.Announce(subject, cost.Resource, -cost.Value, emit);
        emit(new JsonObject
        {
            ["type"] = "tacticUsed",
            ["commander"] = commanderId,
            ["tactic"] = tacticId,
            ["target"] = TacticalQueries.CoordinateJson(target)
        });
        var affected = AffectedUnits(state, ownerId, target, option.Radius);
        foreach (var effect in option.Effects)
            foreach (var unit in affected)
                ApplyTacticEffect(unit, effect, StateJson.Integer(leader, "id"), emit);
    }

    public CapturePlan? PlanCapture(JsonObject state, JsonObject unit, Coord at)
    {
        var map = StateJson.Object(state["map"], "map");
        var board = new TacticalBoard(Grid(state), map);
        if (!board.Contains(at) || effects.CannotCapture(unit))
            return null;
        var index = board.IndexOf(at);
        var player = StateJson.Integer(unit, "owner");
        var owner = StateJson.Integer(map["owners"]![index], "owner");
        if ((owner != 0 && !TacticalQueries.AreEnemies(state, player, owner))
            || !StateJson.IsTrue(content.Get("terrains", StateJson.Text(map["tiles"]![index], "terrain"))["capturable"]))
            return null;
        var settings = CaptureSettings.Read(StateJson.Object(state["rules"], "rules"));
        var maximum = StateJson.Number(content.Get("units", StateJson.Text(unit, "type"))["maxHp"], "maxHp");
        var ratio = Math.Clamp(StateJson.Number(unit["hp"], "hp") / maximum, 0, 1);
        var previous = StateJson.Number(map["captureProgress"]![index], "captureProgress");
        var contribution = settings.Instant ? settings.Required : Math.Max(1, Math.Floor(settings.BaseContribution * ratio + 0.5));
        var progress = Math.Min(settings.Required, previous + contribution);
        return new(at, player, previous, progress - previous, settings.Required, progress);
    }

    public bool CanCapture(JsonObject state, JsonObject unit, Coord at) => PlanCapture(state, unit, at) is not null;

    public void Capture(JsonObject state, JsonObject unit, Coord at, Action<JsonObject> emit)
    {
        var plan = PlanCapture(state, unit, at) ?? throw new IllegalActionException(new ActionRefusal("ability.unusable", new()
        {
            ["abilityId"] = "capture"
        }));
        var map = StateJson.Object(state["map"], "map");
        var index = new TacticalBoard(Grid(state), map).IndexOf(plan.Target);
        if (plan.Captured)
            map["owners"]![index] = plan.Player;
        map["captureProgress"]![index] = plan.Captured ? 0 : plan.Progress;
        emit(new JsonObject
        {
            ["type"] = "capture",
            ["at"] = TacticalQueries.CoordinateJson(plan.Target),
            ["player"] = plan.Player,
            ["progress"] = plan.Progress / plan.Required,
            ["captured"] = plan.Captured
        });
        effects.AwardRankProgress(unit, plan.Captured ? 60 : 20, emit);
    }
}
