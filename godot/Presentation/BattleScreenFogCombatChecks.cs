using System.Text.Json;
using System.Text.Json.Nodes;
using Empire.Application;
using Empire.Core;
using Empire.Core.Determinism;
using Empire.Core.Engine;
using Empire.Core.Geometry;
using Empire.Core.Tactics;
using Empire.Localization;
using Empire.Presentation.Tactical;

namespace Empire.Presentation;

internal static class BattleScreenFogCombatChecks
{
    public static void Check()
    {
        const string spear = "c01.guard-spear";
        const string bow = "c01.ranger-bow";
        var guardAt = new BoardCell(1, 1);
        var archerAt = new BoardCell(0, 1);
        var concealedAt = new BoardCell(3, 1);
        var approach = new Coord(3, 0);
        var defender = TacticalHit.Unit(new(2, 1), 2);
        var level = EcmaJson.Parse("""
            {"schema":3,"id":"test.fog-forecast","width":6,"height":4,
             "terrain":["......","...T.T","......","......"],"rules":{"fog":true},
             "units":[{"key":"guard","unit":"c01.banner-guard","owner":1,"x":1,"y":1,"hp":56,"facing":"east"},
                      {"key":"defender","unit":"c01.swordsman","owner":2,"x":2,"y":1,"facing":"west"},
                      {"key":"interceptor","unit":"c01.roderick","owner":2,"x":3,"y":1,"facing":"west"},
                      {"key":"scout","unit":"c01.engineer","owner":1,"x":1,"y":0,"facing":"east"},
                      {"key":"archer","unit":"c01.archer","owner":1,"x":0,"y":1,"facing":"east"}],
             "players":[{"id":1,"team":1,"color":"#336699","controller":"human","resources":{},"objectives":[{"id":"rout","type":"routEnemies"}]},
                        {"id":2,"team":2,"color":"#993333","controller":"ai","resources":{},"objectives":[{"id":"rout","type":"routEnemies"}]}]}
            """)!.AsObject();
        var engine = new BattleEngine(PresentationJson.Load<JsonArray>("res://data/content-packs.json"));
        var presentation = SessionPresentationText.Compose(new(engine, GodotTextCatalog.LoadSimplifiedChinese(), new Dictionary<string, string>()),
            new JsonArray(level.DeepClone()), """
            {"schema":4,"levels":{"test.fog-forecast":{"title":{"literal":"Fog forecast fixture"},
              "description":{"literal":"Two hidden intervention states on one visible board."},"signals":{},"actors":{},
              "players":{"1":{"name":{"literal":"Allies"},"objectives":{"rout":{"generated":true}}},
                         "2":{"name":{"literal":"Enemies"},"objectives":{"rout":{"generated":true}}}}}}}
            """, Godot.FileAccess.GetFileAsString("res://data/grayflag-content-text.json"));
        var rules = new BattleSessionRules(engine, presentation, new JsonArray());
        GrayFlagSession Session(string stance, int x = 3, bool fog = true)
        {
            var variant = level.DeepClone().AsObject();
            variant["units"]![2]!["reaction"] = stance;
            variant["units"]![2]!["x"] = x;
            variant["rules"]!["fog"] = fog;
            return new(rules, variant);
        }
        string Forecast(GrayFlagSession session, TacticalSelectionController controller)
        {
            var hud = session.ProjectHud(controller.Stamp, controller.Selection, controller.CursorHit, controller.InspectId, false);
            return JsonSerializer.Serialize(hud.Sections.Where(section => section.Key is "forecast" or "forecast-details"));
        }

        var inactive = Session("counter");
        var hidden = Session("support");
        var remote = Session("support", 5);
        var exposed = Session("support", fog: false);
        var initial = hidden.Snapshot();
        const string savedAt = "2026-01-01T00:00:00.000Z";
        var initialSave = engine.SaveBattleJson(initial, savedAt);
        var from = new Coord(guardAt.X, guardAt.Y);
        var to = new Coord(defender.Cell.X, defender.Cell.Y);
        var trueHit = engine.Combat.PreviewAttack(initial, 1, from, to, spear).PrimaryUnit!;
        var visibleHit = engine.Combat.PreviewAttack(inactive.Snapshot(), 1, from, to, spear).PrimaryUnit!;
        Require(trueHit.DamageRecipient == 3 && trueHit.Strike.Damage == 10
            && visibleHit.DamageRecipient == 2 && visibleHit.Strike.Damage == 28,
            "The two real full-battle forecasts must differ by hidden interception and damage.");

        var publicForecasts = new List<string>();
        var recommendations = new List<string>();
        foreach (var session in new[] { inactive, hidden, remote })
        {
            var queries = session.GetTacticalQueries(11);
            Require(queries.Unit(2) is { Visible: true } && queries.Unit(3) is null && queries.Unit(5) is { Visible: true }
                && session.GetSnapshot().VisibleCells!.Contains(concealedAt),
                "A lit forest cell may still conceal its occupant, while real enemies and allies are visible.");
            var preview = queries.Attack(1, defender.Cell, guardAt, spear);
            Require(preview.StrikeDamage == 28 && preview.CounterDamage == (visibleHit.Counter?.Damage ?? 0),
                "The public attack recommendation score must not depend on hidden interception.");
            var controller = new TacticalSelectionController(queries, ["attack"]);
            Require(controller.Click(controller.Stamp, TacticalHit.Unit(guardAt, 1)).Request is null
                && controller.Click(controller.Stamp, TacticalHit.Ground(guardAt)).Request is null
                && controller.ChooseCommand(controller.Stamp, $"attack:{spear}").Request is null
                && controller.Hover(controller.Stamp, defender).Status == TacticalInputStatus.Ready,
                "Manually previewing a visible enemy must not commit an order.");
            publicForecasts.Add(Forecast(session, controller));
            controller = new(queries, ["attack"]);
            controller.Click(controller.Stamp, TacticalHit.Unit(guardAt, 1));
            Require(controller.Click(controller.Stamp, defender) is { Status: TacticalInputStatus.Ready, Request: null }
                && controller.Selection.PreviewTarget == defender,
                "Clicking a visible enemy must arm the real automatic recommendation without committing.");
            if (!ReferenceEquals(session, remote))
            {
                var automatic = session.ProjectHud(controller.Stamp, controller.Selection, controller.CursorHit, controller.InspectId, false);
                var rows = automatic.Sections.Single(section => section.Key == "forecast").Rows;
                Require(rows.Single(row => row.Key == "strike").Impact!.Reasons.SequenceEqual(
                        new[] { new TacticalHudStrikeReason("position.side-attack", "侧击") })
                    && rows.Single(row => row.Key == "counter").Impact!.Reasons.Count == 0,
                    "The same visible side attack must explain the same primary strike in both hidden states, never the counter.");
                recommendations.Add(JsonSerializer.Serialize(new { controller.Selection.Context, controller.Selection.Path,
                    controller.Selection.TargetSubjects, Forecast = Forecast(session, controller) }));
            }

            controller = new(queries, ["attack"]);
            controller.Click(controller.Stamp, TacticalHit.Unit(archerAt, 5));
            var options = queries.CommandsAt(5, archerAt);
            Require(options.Single(command => command.Weapon == bow).TargetSubjects.SequenceEqual(
                new[] { TacticalTarget.Unit(defender.Cell, 2) }),
                "The weapon menu must offer the visible enemy, not a hidden unit or a friendly one.");
            Require(controller.ChooseCommand(controller.Stamp, $"attack:{bow}").Request is null
                && controller.Overlay().Attack.SequenceEqual(new[] { defender.Cell }),
                "The actual target overlay must not mark a concealed ranged target.");
            Require(session.Revision == 0 && session.ActionLog.Count == 0 && session.Events.Count == 0,
                "Forecast, attack-target selection and recommendations must leave the battle unmodified.");
        }
        Require(publicForecasts[0] == publicForecasts[1] && publicForecasts[1] == publicForecasts[2]
            && !publicForecasts[0].Contains("interceptor", StringComparison.Ordinal)
            && recommendations[0] == recommendations[1],
            "Damage, HP, identity, portraits, details and automatic selection must be independent of hidden interference.");
        Require(exposed.GetTacticalQueries(11).Attack(1, defender.Cell, guardAt, spear).StrikeDamage == 10,
            "Without fog, the full visible interception must remain in the forecast.");

        const string satchel = "c01.satchel-charge";
        var hypothetical = new BoardCell(approach.X, approach.Y);
        var visibleOnly = inactive.GetTacticalQueries(11).Attack(4, defender.Cell, hypothetical, satchel);
        var withHiddenSupport = hidden.GetTacticalQueries(11).Attack(4, defender.Cell, hypothetical, satchel);
        Require(visibleOnly.SplashDamage == 0 && JsonSerializer.Serialize(visibleOnly) == JsonSerializer.Serialize(withHiddenSupport)
            && engine.Combat.PreviewAttack(inactive.Snapshot(), 4, approach, to, satchel)
                .UnitHits.Any(hit => hit.Target == 3 && !hit.Primary)
            && EcmaJson.DeepEquals(hidden.Snapshot(), initial),
            "A hypothetical adjacent attack must not reveal the unseen unit or add its area damage to the visible score.");

        var old = hidden.GetTacticalQueries(11);
        var attack = new TacticalSelectionController(old, ["attack"]);
        attack.Click(attack.Stamp, TacticalHit.Unit(guardAt, 1));
        attack.Click(attack.Stamp, TacticalHit.Ground(guardAt));
        attack.ChooseCommand(attack.Stamp, $"attack:{spear}");
        attack.Hover(attack.Stamp, defender);
        var command = attack.ConfirmPreview(attack.Stamp, defender).Request?.Action;
        Require(command is not null && hidden.Dispatch(command.Value, hidden.Revision).Accepted
            && hidden.Events.Single(value => value["type"]!.GetValue<string>() == "attack")["defender"]!.GetValue<int>() == 3,
            "Explicit application must still resolve the real intercepting unit, not the observed forecast.");
        Require(hidden.Undo(hidden.Revision).Accepted && engine.SaveBattleJson(hidden.Snapshot(), savedAt) == initialSave,
            "Undo must restore the exact saved battle, independent of forecast calls.");
        ExpectStale(() => old.Attack(1, defender.Cell, guardAt, spear));

        var scout = TacticalQueries.RequireUnit(hidden.Snapshot(), 4);
        var scoutAt = TacticalQueries.Position(scout);
        var path = engine.Space.PathTo(engine.Space.ComputeMoveField(initial, scout), initial, approach);
        Require(path is not null && path[0] == scoutAt, "The fixture scout must have a canonical approach to the forest.");
        var move = new JsonObject
        {
            ["kind"] = "command", ["unit"] = 4, ["path"] = TacticalQueries.PathJson(path!),
            ["command"] = new JsonObject { ["ability"] = "wait" }
        };
        var beforeMove = hidden.GetTacticalQueries(11);
        Require(beforeMove.Attack(1, defender.Cell, guardAt, spear).StrikeDamage == 28
            && hidden.Dispatch(EcmaJson.ToElement(move), hidden.Revision).Accepted,
            "The real scout movement, not a hypothetical strike destination, must advance visibility.");
        var revealed = hidden.GetTacticalQueries(11);
        Require(revealed.Unit(3) is { Visible: true }
            && revealed.Attack(1, defender.Cell, guardAt, spear).StrikeDamage == 10,
            "The changed committed observation must disclose the now-visible interceptor.");
        Require(hidden.Undo(hidden.Revision).Accepted && engine.SaveBattleJson(hidden.Snapshot(), savedAt) == initialSave
            && hidden.GetTacticalQueries(11).Attack(1, defender.Cell, guardAt, spear).StrikeDamage == 28
            && GrayFlagSession.FromSave(rules, hidden.Save()).GetTacticalQueries(11)
                .Attack(1, defender.Cell, guardAt, spear).StrikeDamage == 28,
            "Undo and reload must restore the same concealed forecast without reusing stale observation state.");
        var elevated = Session("counter", x: 5, fog: false).Snapshot();
        TacticalQueries.RequireUnit(elevated, 2)["facing"] = "north";
        var flanker = TacticalQueries.RequireUnit(elevated, 5);
        flanker["x"] = 3;
        flanker["y"] = 1;
        elevated["map"]!["elevation"]![engine.Space.Board(elevated).IndexOf(from)] = 2;
        CheckReasons(elevated, new("elevation.high-ground", "高地"), new("position.side-attack", "侧击"));
        elevated["rules"]!["highGroundDamageMultiplier"] = 1;
        CheckReasons(elevated, new("position.side-attack", "侧击"), new("position.flank", "夹击"));

        void CheckReasons(JsonObject state, params TacticalHudStrikeReason[] expected)
        {
            var sample = GrayFlagSession.FromSave(rules, engine.SaveBattle(state, savedAt));
            var controller = new TacticalSelectionController(sample.GetTacticalQueries(11), ["attack"]);
            controller.Click(controller.Stamp, TacticalHit.Unit(guardAt, 1));
            controller.Click(controller.Stamp, TacticalHit.Ground(guardAt));
            controller.ChooseCommand(controller.Stamp, $"attack:{spear}");
            controller.Hover(controller.Stamp, defender);
            TacticalHudImpact Impact() => sample.ProjectHud(controller.Stamp, controller.Selection, controller.CursorHit, controller.InspectId, false)
                .Sections.Single(section => section.Key == "forecast").Rows.Single(row => row.Key == "strike").Impact!;
            var impact = Impact();
            var repeated = Impact();
            Require(impact.Reasons.SequenceEqual(expected), "The primary HUD exposes at most two active reasons in canonical order.");
            Require(impact == repeated && impact.GetHashCode() == repeated.GetHashCode(),
                "Reading identical reasons again must preserve the forecast's value identity for native card retention.");
            controller.Back(controller.Stamp);
            Require(sample.ProjectHud(controller.Stamp, controller.Selection, controller.CursorHit, controller.InspectId, false)
                .Sections.All(section => section.Key != "forecast") && sample.Revision == 0,
                "Cancel clears the primary reason with the forecast and never writes an action.");
        }
        Godot.GD.Print("FOG_COMBAT_OBSERVATION passed: same public forecast, target overlay and recommendation; full interception on confirm; reveal, undo and load.");
        Godot.GD.Print("STRIKE_REASONS passed: public side, ordered cap, neutral omission, value identity and cancellation.");
    }

    private static void ExpectStale(Action read)
    {
        try { read(); }
        catch (DomainInvariantException error) when (error.Message.Contains("stale", StringComparison.Ordinal)) { return; }
        throw new InvalidOperationException("A tactical attack read from a discarded revision must be stale.");
    }

    private static void Require(bool condition, string explanation)
    {
        if (!condition)
            throw new InvalidOperationException(explanation);
    }
}
