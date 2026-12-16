using System.Text.Json.Nodes;
using Empire.Core.Geometry;
using Empire.Core.Registries;
using Empire.Core.Resources;
using Empire.Core.State;
using Empire.Core.Tactics;
using static Empire.Core.State.StateJson;
using Amount = Empire.Core.Resources.BattleResources.Amount;

namespace Empire.Core.Lifecycle;

// Sources and projected amounts carry no live account, mutable entity, or session state.
public abstract record IncomeSource(int Owner, IReadOnlyList<Amount> Grants);
public sealed record CommanderIncome(int Owner, string CommanderId, int UnitId, IReadOnlyList<Amount> Grants)
    : IncomeSource(Owner, Grants);
public sealed record BaseIncome(int Owner, IReadOnlyList<Amount> Grants) : IncomeSource(Owner, Grants);
public sealed record SiteIncome(int Owner, Coord At, string TerrainId, IReadOnlyList<Amount> Grants)
    : IncomeSource(Owner, Grants);

public sealed record RoundIncomePlan(IReadOnlyList<CommanderIncome> Commanders, BaseIncome Base, IReadOnlyList<SiteIncome> Sites)
{
    internal IEnumerable<Amount> CommanderGrants => Commanders.SelectMany(commander => commander.Grants);
    private IEnumerable<Amount> SiteGrants => Sites.SelectMany(site => site.Grants);
    internal IEnumerable<Amount> TerritoryGrants => Base.Grants.Concat(SiteGrants);
    public IEnumerable<Amount> NominalGrants => Base.Grants.Concat(CommanderGrants).Concat(SiteGrants);
}

public sealed record IncomeModifier(string Id, double Priority, Func<IncomeSource, Amount, double> Adjust)
    : IPrioritizedEntry;

public sealed class IncomeModifierRegistry : PriorityRegistry<IncomeModifier, IncomeModifierRegistry>
{
    public IncomeModifierRegistry() : base("income modifier") { }
    public IncomeModifierRegistry Clone() => CopyInto(new());

    protected override void ValidateEntry(IncomeModifier entry)
    {
        if (string.IsNullOrWhiteSpace(entry.Id) || !double.IsFinite(entry.Priority) || entry.Adjust is null)
            throw new DomainInvariantException("Income modifiers require an id, finite priority and adjustment function.");
    }
}

/// <summary>Build one income plan for preview and settlement. Only Resolve may credit the accounts.</summary>
public sealed class RoundIncome
{
    private readonly ReadOnlyContent catalog;
    private readonly BattleResources resources;
    private readonly IReadOnlyList<IncomeModifier> modifiers;

    internal RoundIncome(ReadOnlyContent catalog, BattleResources resources, IncomeModifierRegistry registry)
    {
        this.catalog = catalog;
        this.resources = resources;
        modifiers = registry.Ordered();
    }

    public RoundIncomePlan Plan(JsonObject state, int owner) => Query(state, owner).Plan;

    public SiteIncome Site(JsonObject state, Coord at) => Site(new TacticalBattlefield(state, catalog).Cell(at));

    internal void Resolve(JsonObject state, int owner, Action<JsonObject> emit)
    {
        var (player, leaders, plan) = Query(state, owner);
        foreach (var commander in leaders)
            commander["usedTactics"] = new JsonArray();
        var subject = new BattleResources.Subject("player", player);
        // Preserve the two historical settlement batches: each is rounded and capped independently.
        Grant(plan.CommanderGrants);
        Grant(plan.TerritoryGrants);

        void Grant(IEnumerable<Amount> grants)
        {
            foreach (var grant in resources.Totals(grants))
            {
                if (!resources.HasAccount(subject, grant.Resource))
                    continue;
                var amount = resources.Credit(subject, grant.Resource, grant.Value);
                resources.Announce(subject, grant.Resource, amount, emit);
            }
        }
    }

    private (JsonObject Player, JsonObject[] Leaders, RoundIncomePlan Plan) Query(JsonObject state, int owner)
    {
        var player = TurnOrderSystem.Player(state, owner);
        var liveUnits = Objects(state["units"], "units").Select(unit => Integer(unit, "id")).ToHashSet();
        var leaders = Objects(state["commanders"], "commanders").Where(commander => Integer(commander, "owner") == owner
            && liveUnits.Contains(Integer(commander, "unitId"))).ToArray();
        var commanders = leaders.Select(commander => Apply(new CommanderIncome(owner, Text(commander, "id"),
            Integer(commander, "unitId"), ReadGrants(commander["turnGrants"])))).ToArray();
        var baseline = Apply(new BaseIncome(owner, ReadGrants(state["rules"]!["baseResourceGrants"])));
        var sites = new TacticalBattlefield(state, catalog).OwnedCells(owner)
            .Select(Site).Where(site => site.Grants.Count > 0).ToArray();
        return (player, leaders, new RoundIncomePlan(System.Array.AsReadOnly(commanders), baseline, System.Array.AsReadOnly(sites)));
    }

    private SiteIncome Site(TacticalCell cell) => Apply(new SiteIncome(cell.Owner, cell.At,
        cell.Terrain.GetProperty("id").GetString()!, cell.OwnerTurnGrants));

    private T Apply<T>(T source) where T : IncomeSource
    {
        // Neutral sites show their authored production, without a non-existent player's bonuses.
        if (source.Owner == 0 || modifiers.Count == 0 || source.Grants.Count == 0)
            return source;
        var grants = source.Grants.ToArray();
        for (var i = 0; i < grants.Length; i++)
            foreach (var modifier in modifiers)
            {
                var value = modifier.Adjust(source, grants[i]);
                if (value < 0 || !double.IsFinite(value))
                    throw new DomainInvariantException($"Invalid {grants[i].Resource} income from '{modifier.Id}'.");
                grants[i] = grants[i] with { Value = value };
            }
        return source with { Grants = System.Array.AsReadOnly(grants) };
    }

    private static IReadOnlyList<Amount> ReadGrants(JsonNode? grants) => System.Array.AsReadOnly(
        Objects(grants, "turn grants").Select(grant => new Amount(Text(grant, "resource"),
            Number(grant["amount"], "grant amount"))).ToArray());
}
