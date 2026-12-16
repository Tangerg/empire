using System.Text.Json.Nodes;
using Empire.Core;
using Empire.Core.Composition;
using Empire.Core.Determinism;
using Empire.Core.Engine;
using Empire.Core.Geometry;
using Empire.Core.Lifecycle;
using Empire.Core.State;
using Empire.Core.Tactics;

internal static class RoundIncomeChecks
{
    private static readonly Coord Village = new(1, 1);
    private const string Tactic = "c01.gray-rally";

    public static void Run(string oracleRoot)
    {
        var packs = EcmaJson.Parse(File.ReadAllText(Path.Combine(oracleRoot, "../../data/content-packs.json")))!.AsArray();
        var catalog = new ReadOnlyContent(packs);
        var fix = Contribution(new("income.test.a-quarter", 100, (_, grant) =>
            grant.Resource == "funds" ? .25 : grant.Value));
        var doubleAmount = Contribution(new("income.test.z-double", 100, (_, grant) =>
            grant.Resource == "funds" ? 2 * grant.Value : grant.Value));
        var engine = BattleEngineFactory.Create(catalog, [doubleAmount, fix]);
        var sameRules = BattleEngineFactory.Create(catalog, [fix, doubleAmount]);

        foreach (var capacity in new[] { 5, 7 })
        {
            var level = Level(capacity);
            var battle = engine.CreateBattle(level);
            var before = battle.Snapshot();
            var beforeHash = battle.StateHash;
            var forecast = engine.Income.Plan(before, 1);
            Require(forecast.Commanders.Single().UnitId == 1
                && forecast.Commanders.Single().Grants.Single().Value == .5
                && forecast.Base.Grants.Count == 0
                && forecast.Sites.Single().At == Village
                && forecast.Sites.Single().TerrainId == "village"
                && forecast.Sites.Single().Grants.Single().Value == .5
                && forecast.NominalGrants.Sum(grant => grant.Value) == 1,
                "The preview exposes the ordered plugin-adjusted amounts and their actual commander and site sources.");
            Require(engine.Income.Site(before, Village).Grants.Single().Value == .5 &&
                sameRules.Income.Plan(before, 1).NominalGrants.Sum(grant => grant.Value) == 1 &&
                StateDigest.Hash(before) == beforeHash && engine.Income.Plan(before, 2).Sites.Count == 0,
                "Site and account preview share the ordered projection, which may not mutate state or credit the other side.");

            try
            {
                engine.Income.Plan(before, 99);
                throw new InvalidOperationException("An unknown side acquired a nominal income plan.");
            }
            catch (DomainInvariantException error) when (error.Message.Contains("unknown player", StringComparison.Ordinal)) { }

            var recorder = engine.RecordBattle(before);
            var handoff = new JsonObject { ["kind"] = "endTurn" };
            battle.Dispatch(handoff);
            recorder.Record(handoff);
            var resume = sameRules.LoadSavedBattle(engine.SaveBattle(battle.Snapshot()));
            var receipt = battle.Dispatch(handoff);
            recorder.Record(handoff);
            var funds = receipt.Events.Where(e => Field(e, "type") == "resourceChanged" && Field(e, "resource") == "funds")
                .Select(e => (Num(e["amount"]), Num(e["current"]))).ToArray();
            var after = battle.Snapshot();
            var current = Num(TacticalQueries.Player(after, 1)["resources"]!["funds"]!["current"]);
            Require(funds.SequenceEqual(capacity == 5 ? new[] { (1d, 5d) } : new[] { (1d, 5d), (1d, 6d) })
                && current == Math.Min(6, capacity),
                "Commander and territory grants round separately; a full account emits no second grant.");
            Require(resume.Dispatch(handoff).StateHash == receipt.StateHash,
                "The same contribution set must settle the same batch after save and reload.");
            var replay = sameRules.ReplayBattle(level, recorder.Replay(after));
            Require(replay.DivergedAt is null && EcmaJson.DeepEquals(after, replay.State),
                "Installing the same contributions in another order must not alter playback.");
        }

        var invalid = Contribution(new("income.test.invalid", 100, (source, grant) =>
            source is SiteIncome { Owner: 1 } ? double.PositiveInfinity : grant.Value));
        var broken = BattleEngineFactory.Create(catalog, [invalid]).CreateBattle(Level(7));
        var prior = broken.Dispatch(new JsonObject { ["kind"] = "endTurn" });
        var wait = broken.Dispatch(new JsonObject
        {
            ["kind"] = "command", ["unit"] = 2, ["path"] = TacticalQueries.PathJson([new Coord(4, 1)]),
            ["command"] = new JsonObject { ["ability"] = "wait" },
        });
        try
        {
            broken.Dispatch(new JsonObject { ["kind"] = "endTurn" });
            throw new InvalidOperationException("A non-finite grant was accepted.");
        }
        catch (DomainInvariantException error) when (error.Message.Contains("income.test.invalid", StringComparison.Ordinal)) { }
        Require(broken.StateHash == wait.StateHash, "A bad income proposal must not partly advance the handoff or credit an account.");
        broken.Restore(wait);
        Require(broken.StateHash == prior.StateHash, "The prior legal wait remains undoable.");
    }

    private static EnginePlugin Contribution(IncomeModifier modifier) => new(modifier.Id, 1,
        context => context.Require(BattleCapabilities.IncomeModifiers).Register(modifier),
        requiresCapabilities: [BattleCapabilities.IncomeModifiers]);

    private static JsonObject Level(int capacity)
    {
        var level = SiteControlChecks.Fixture();
        level["id"] = "test.round-income";
        level["owners"] = new JsonArray(new JsonObject { ["x"] = Village.X, ["y"] = Village.Y, ["owner"] = 1 });
        level["players"]![0]!["resources"]!["funds"]!["current"] = 4;
        level["players"]![0]!["resources"]!["funds"]!["capacity"] = capacity;
        level["rules"]!["baseResourceGrants"] = new JsonArray();
        level["commanders"] = new JsonArray(new JsonObject
        {
            ["id"] = "income-test-command",
            ["unitKey"] = "capturer",
            ["radius"] = 1,
            ["turnGrants"] = new JsonArray(new JsonObject { ["resource"] = "funds", ["amount"] = 1 }),
            ["tactics"] = new JsonArray(Tactic),
        });
        return level;
    }

    private static double Num(JsonNode? value) => EcmaJson.ToElement(value).GetDouble();
    private static string Field(JsonObject value, string name) => value[name]!.GetValue<string>();
    private static void Require(bool value, string message)
    {
        if (!value) throw new InvalidOperationException(message);
    }
}
