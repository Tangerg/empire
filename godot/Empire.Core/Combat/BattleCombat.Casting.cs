using System.Text.Json.Nodes;
using Empire.Core.Geometry;
using Empire.Core.State;
using Empire.Core.Tactics;

namespace Empire.Core.Combat;

/// <summary>Ability is declaration metadata; due casts resolve through the canonical combat plan.</summary>
public sealed record CastDeclaration(JsonObject Caster, string Ability, JsonObject Weapon, Coord Target, Coord Origin);

public sealed partial class BattleCombat
{
    public JsonObject BeginCast(JsonObject state, CastDeclaration declaration, Action<JsonObject> emit)
    {
        var (caster, ability, weapon, target, origin) = declaration;
        var castTurns = StateJson.Number(weapon["castTurns"], "castTurns");
        if (castTurns <= 0)
            throw new DomainInvariantException($"weapon \"{StateJson.Text(weapon, "id")}\" resolves immediately and cannot be charged");
        var id = StateJson.Integer(caster, "id");
        var declared = StateJson.Number(state, "actorTurns", 0);
        var duration = Math.Max(1, StateJson.Round(castTurns));
        var cast = new JsonObject
        {
            ["caster"] = id,
            ["owner"] = caster["owner"]!.DeepClone(),
            ["ability"] = ability,
            ["weapon"] = weapon["id"]!.DeepClone(),
            ["target"] = TacticalQueries.CoordinateJson(target),
            ["origin"] = TacticalQueries.CoordinateJson(origin),
            ["declaredAt"] = declared,
            ["resolveAt"] = declared + duration
        };
        if (!PendingCastSchedule.TrySchedule(state, cast))
            throw new IllegalActionException(new ActionRefusal("combat.already_casting", new()
            {
                ["unitId"] = id
            }));
        emit(new JsonObject
        {
            ["type"] = "castBegan",
            ["unit"] = id,
            ["weapon"] = weapon["id"]!.DeepClone(),
            ["at"] = TacticalQueries.CoordinateJson(target),
            ["turns"] = duration
        });
        return cast;
    }
    public void ResolveDueCasts(JsonObject state, Action<JsonObject> emit)
    {
        foreach (var cast in PendingCastSchedule.TakeDue(state))
        {
            var target = TacticalQueries.Position(cast["target"]!.AsObject());
            var origin = TacticalQueries.Position(cast["origin"]!.AsObject());
            var id = StateJson.Integer(cast, "caster");
            var weaponId = StateJson.Text(cast, "weapon");
            void Cancel(string reason) => emit(new JsonObject
            {
                ["type"] = "castCancelled",
                ["unit"] = id,
                ["weapon"] = weaponId,
                ["at"] = TacticalQueries.CoordinateJson(target),
                ["reason"] = reason
            });
            var caster = TacticalQueries.UnitById(state, id);
            if (caster is null)
            {
                Cancel("casterLost");
                continue;
            }
            var weapon = Forecasts.ReadyWeapon(state, caster, weaponId);
            if (weapon is null)
            {
                Cancel("weaponUnavailable");
                continue;
            }
            if (!HostileActionAllowed(state, StateJson.Integer(caster, "owner"), origin, target))
            {
                Cancel("targetProtected");
                continue;
            }
            if (AreaShapes.Get(StateJson.Text(weapon, "area")).NeedsOccupant && TacticalQueries.UnitAt(state, target) is null)
            {
                Cancel("targetVacated");
                continue;
            }
            emit(new JsonObject { ["type"] = "castResolved", ["unit"] = id, ["weapon"] = weaponId, ["at"] = TacticalQueries.CoordinateJson(target) });
            ExecutePlan(state, Forecast(state, caster, target, origin, weaponId), emit);
        }
    }
}
