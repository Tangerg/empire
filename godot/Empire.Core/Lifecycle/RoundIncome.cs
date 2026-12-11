using System.Text.Json.Nodes;
using Empire.Core.Geometry;
using Empire.Core.Resources;
using Empire.Core.State;
using Empire.Core.Tactics;
using static Empire.Core.State.StateJson;

namespace Empire.Core.Lifecycle;

public sealed record CommanderIncome(string CommanderId, IReadOnlyList<BattleResources.Amount> Grants);
public sealed record SiteIncome(Coord At, IReadOnlyList<BattleResources.Amount> Grants);
public sealed record RoundIncomePlan(IReadOnlyList<CommanderIncome> Commanders, IReadOnlyList<BattleResources.Amount> Base,
    IReadOnlyList<SiteIncome> Sites);

/// <summary>Read-only round grant sources, shared by settlement and the player forecast.</summary>
public static class RoundIncome
{
    internal static IEnumerable<JsonObject> ActiveCommanders(JsonObject state, int owner)
    {
        var liveUnits = Objects(state["units"], "units").Select(unit => Integer(unit, "id")).ToHashSet();
        return Objects(state["commanders"], "commanders").Where(commander => Integer(commander, "owner") == owner
            && liveUnits.Contains(Integer(commander, "unitId")));
    }

    internal static IReadOnlyList<BattleResources.Amount> ReadGrants(JsonNode? grants) => System.Array.AsReadOnly(
        Objects(grants, "turn grants").Select(grant => new BattleResources.Amount(Text(grant, "resource"),
            Number(grant["amount"], "grant amount"))).ToArray());

    internal static IReadOnlyList<BattleResources.Amount> BaseGrants(JsonObject state) =>
        ReadGrants(state["rules"]!["baseResourceGrants"]);

    internal static IEnumerable<SiteIncome> SiteGrants(ReadOnlyContent catalog, JsonObject state, int owner) =>
        new TacticalBattlefield(state, catalog).OwnedCells(owner).Select(cell => new SiteIncome(cell.At, cell.OwnerTurnGrants))
            .Where(site => site.Grants.Count > 0);

    public static RoundIncomePlan Plan(ReadOnlyContent catalog, JsonObject state, int owner) => new(
        System.Array.AsReadOnly(ActiveCommanders(state, owner).Select(commander =>
            new CommanderIncome(Text(commander, "id"), ReadGrants(commander["turnGrants"]))).ToArray()),
        BaseGrants(state), System.Array.AsReadOnly(SiteGrants(catalog, state, owner).ToArray()));
}
