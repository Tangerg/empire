using System.Text.Json.Nodes;
using Empire.Core.Geometry;
using Empire.Core.Registries;
using Empire.Core.State;
using Empire.Core.Tactics;
using static Empire.Core.State.StateJson;

namespace Empire.Core.Lifecycle;

// Values for this phase only. Systems never receive the unit, the battle draft or an emitter.
public readonly record struct ActionClock(bool Spent, bool Casting, int WeaponCount);
public readonly record struct RecoverySource(double MissingHp, double SiteRate);
public readonly record struct ActorRefreshComponents(int UnitId, int Owner, Coord At,
    ActionClock Clock, RecoverySource Recovery);

public readonly record struct RefreshRequest(int CooldownTicks, bool RestoreAction, double Healing);
public sealed record ActorRefreshSystem(string Id, double Priority,
    Func<ActorRefreshComponents, RefreshRequest, RefreshRequest> Propose) : IPrioritizedEntry;

public sealed class ActorRefreshRegistry : PriorityRegistry<ActorRefreshSystem, ActorRefreshRegistry>
{
    public ActorRefreshRegistry() : base("actor refresh system") { }
    public ActorRefreshRegistry Clone() => CopyInto(new());

    protected override void ValidateEntry(ActorRefreshSystem entry)
    {
        if (string.IsNullOrWhiteSpace(entry.Id) || !double.IsFinite(entry.Priority) || entry.Propose is null)
            throw new DomainInvariantException("Actor refresh systems require an id, finite priority and proposal function.");
    }

    public static ActorRefreshRegistry Core() => new ActorRefreshRegistry()
        .Register(new("core.cooldown", 100, static (actor, request) => actor.Clock.WeaponCount == 0
            ? request : request with { CooldownTicks = checked(request.CooldownTicks + 1) }))
        .Register(new("core.readiness", 200, static (actor, request) => actor.Clock.Spent && !actor.Clock.Casting
            ? request with { RestoreAction = true } : request))
        .Register(new("core.site-recovery", 300, static (actor, request) => actor.Recovery.MissingHp > 0
            ? request with { Healing = request.Healing + actor.Recovery.SiteRate } : request));
}

public sealed class ActorRefresh
{
    private readonly ReadOnlyContent content;
    private readonly IReadOnlyList<ActorRefreshSystem> systems;

    internal ActorRefresh(ReadOnlyContent content, ActorRefreshRegistry registry)
    {
        this.content = content;
        systems = registry.Ordered();
    }

    // Quote a wait at the proposed cell, before any intervening attacks or status ticks.
    public double PreviewRecovery(JsonObject state, int unitId, Coord at)
    {
        var unit = TacticalQueries.RequireUnit(state, unitId);
        var health = new UnitHealth(content, unit);
        var cell = new TacticalBattlefield(state, content).Cell(at);
        var actor = Read(state, unit, cell, health);
        var stopped = actor with { Clock = actor.Clock with { Spent = true } };
        return health.HealingAmount(Plan(stopped).Healing);
    }

    internal void Resolve(JsonObject state, int owner, IReadOnlyList<int> actors, Action<JsonObject> emit)
    {
        var battlefield = new TacticalBattlefield(state, content);
        foreach (var id in actors)
        {
            // Status resolution can remove a unit or transfer it before this phase.
            var unit = TacticalQueries.UnitById(state, id);
            if (unit is null || Integer(unit, "owner") != owner)
                continue;
            var health = new UnitHealth(content, unit);
            var actor = Read(state, unit, battlefield.Cell(TacticalQueries.Position(unit)), health);
            var request = Plan(actor);
            if (request.CooldownTicks > 0)
                foreach (var pair in Object(unit["weaponState"], "weapon state"))
                {
                    var runtime = Object(pair.Value, "weapon runtime");
                    runtime["cooldownRemaining"] = Math.Max(0, Number(runtime["cooldownRemaining"], "cooldown") - request.CooldownTicks);
                }
            if (request.RestoreAction)
                unit["done"] = false;
            if (request.Healing <= 0)
                continue;
            var healed = health.Heal(request.Healing);
            if (healed > 0)
                emit(new JsonObject { ["type"] = "regen", ["unit"] = id, ["amount"] = healed });
        }
    }

    private static ActorRefreshComponents Read(JsonObject state, JsonObject unit, TacticalCell cell, UnitHealth health)
    {
        var id = Integer(unit, "id");
        var owner = Integer(unit, "owner");
        var casting = Objects(state["pendingCasts"], "pendingCasts").Any(cast => Integer(cast, "caster") == id);
        return new ActorRefreshComponents(id, owner, cell.At,
            new ActionClock(IsTrue(unit["done"]), casting, Object(unit["weaponState"], "weapon state").Count),
            new RecoverySource(health.Missing, cell.RecoveryRate(owner)));
    }

    private RefreshRequest Plan(ActorRefreshComponents actor)
    {
        var request = new RefreshRequest();
        foreach (var system in systems)
        {
            request = system.Propose(actor, request);
            if (request.CooldownTicks < 0 || request.Healing < 0 || !double.IsFinite(request.Healing)
                || (actor.Clock.Casting && request.RestoreAction))
                throw new DomainInvariantException($"Invalid actor refresh request from '{system.Id}' for unit {actor.UnitId}.");
        }
        return request;
    }
}
