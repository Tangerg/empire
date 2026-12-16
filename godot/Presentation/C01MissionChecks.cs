using System.Text.Json.Nodes;
using Empire.Application;
using Empire.Core.Determinism;
using Empire.Core.Engine;
using Empire.Core.Geometry;
using Empire.Core.Objectives;
using Empire.Core.Tactics;
using Empire.Presentation.Tactical;
using Empire.Presentation.Feedback;
using Empire.Localization;
using Godot;

namespace Empire.Presentation;
/// <summary>Detached objective negatives and authored campaign routes test different boundaries.</summary>
public partial class C01MissionChecks : Node
{
    public override void _Ready()
    {
        try
        {
            var engine = new BattleEngine(PresentationJson.Load<JsonArray>("res://data/content-packs.json"));
            Run(engine, BattleTextChecks.OpeningLevel());
            CheckCampaignRoutes(engine);
            GetTree().Quit(0);
        }
        catch (Exception error) { GD.PushError(error.ToString()); GetTree().Quit(1); }
    }
    internal static void UseAnsweringFerryRoute(JsonArray actions)
    {
        // The same opening and orders: stop on shore and do not attack the surrendering archer.
        actions[15]!["path"]!.AsArray().Add(new JsonObject { ["x"] = 11, ["y"] = 15 });
        foreach (var index in new[] { 17, 18 })
            actions[index]!["command"] = new JsonObject { ["ability"] = "wait" };
        actions[33]!["path"]!.AsArray().RemoveAt(0);
    }

    // The capture harness resumes the same verified, settled campaign through
    // the public menu. It never edits history or injects a made-up story response.
    internal static void CheckCampaignRoutes(BattleEngine engine, Action<JsonObject, JsonObject>? witnessSlot = null, bool litWitness = true, Action<CampaignBattleSummary, CampaignShellView, CampaignRosterResult>? resultWitness = null)
    {
        var text = GodotTextCatalog.LoadSimplifiedChinese();
        var presentation = BattleTextChecks.Session(engine, text);
        var levels = PresentationJson.Load<JsonArray>("res://data/grayflag-campaign-levels.json");
        var definition = PresentationJson.Load<JsonObject>("res://data/grayflag-campaign.json");
        var rules = new CampaignApplicationRules(engine, presentation);
        var story = StoryDocument.Load(text);
        var aftermath = story.Stories.Single(s => s.Id == "c01/aftermath-01");
        var portraits = PortraitCatalogResources.Load();
        var art = NarrativePresentationDocument.Load(text, portraits);
        foreach (var (file, answer) in new[] { ("c01-steady-victory", false), ("c01-rush-victory", false),
            ("c01-lower-victory", false), ("c01-lower-victory", true) })
        {
            if (witnessSlot is not null && (file != "c01-lower-victory" || answer != litWitness)) continue;
            var route = PresentationJson.Load<JsonObject>($"res://tests/native/{file}.json");
            var choice = route["choice"]!.GetValue<string>();
            var campaign = new GrayFlagCampaign(rules, definition, levels);
            ReachOpening(campaign, choice, route["levelId"]!.GetValue<string>());
            campaign.BeginBattle();
            Check(StateDigest.Hash(campaign.Battle!.Snapshot()) == route["initialStateHash"]!.GetValue<string>(),
                $"{choice} must start from the authored C01 deployment and campaign funds.");
            var actions = route["actions"]!.AsArray();
            if (answer)
            {
                UseAnsweringFerryRoute(actions);
                AssertLocations(campaign.Battle.Snapshot(), [new(13, 10), new(12, 7), new(15, 9)]);
            }
            for (var index = 0; index < actions.Count; index++)
            {
                var battle = campaign.Battle!;
                var action = actions[index]!.AsObject();
                Check(!battle.IsConcluded, $"{choice} cannot finish before recorded order {index}.");
                if (file == "c01-steady-victory" && index == 44)
                {
                    var defenseRoute = new GrayFlagCampaign(rules, definition, levels);
                    defenseRoute.Load(campaign.Save());
                    CheckOptionalDefense(engine, text, defenseRoute, actions);
                }
                if (file == "c01-rush-victory" && index == actions.Count - 1)
                {
                    var supportRoute = new GrayFlagCampaign(rules, definition, levels);
                    supportRoute.Load(campaign.Save());
                    CheckOptionalSupport(supportRoute, action);
                }
                if (battle.IsComputerTurn)
                {
                    Check(EcmaJson.DeepEquals(engine.Ai.ChooseAction(battle.Snapshot()), action),
                        $"{choice} recorded order {index} must match the live opponent.");
                    Check(battle.AdvanceComputerStep() is { Committed: true }, $"AI order {index} failed to commit.");
                }
                else
                {
                    var beforeLamp = answer && index == 15 ? battle.Snapshot() : null;
                    if (beforeLamp is not null)
                    {
                        AssertLocations(beforeLamp, [new(13, 9), new(12, 9), new(13, 10)]);
                        var late = new GrayFlagCampaign(rules, definition, levels);
                        late.Load(campaign.Save());
                        CheckFerryArrival(engine, text, presentation.Battle, battle, late.Battle!);
                    }
                    var result = battle.Dispatch(EcmaJson.ToElement(action), battle.Revision);
                    Check(result.Accepted, $"{choice} order {index} was rejected: {result.Message}");
                    if (beforeLamp is not null)
                    {
                        var lit = battle.Snapshot();
                        AssertLocations(lit, [new(13, 9), new(12, 9)]);
                        Check(lit["markers"]!.AsArray().OfType<JsonObject>().Any(m => m["kind"]!.GetValue<string>() == "surrendered"
                            && m["fallenUnit"]?["key"]?.GetValue<string>() == "vanguard-archer"),
                            "A living ferryman must lay down his bow, not leave a corpse.");
                        Check(battle.Undo(battle.Revision).Accepted && EcmaJson.DeepEquals(beforeLamp, battle.Snapshot()),
                            "Undo must restore the sentry, lamp, and one-shot trigger ledger.");
                        AssertLocations(battle.Snapshot(), [new(13, 9), new(12, 9), new(13, 10)]);
                        GD.Print("C01_VANGUARD_LOCATIONS opening=3 round2=3 public_departure=2 undo=3");
                        Check(battle.Dispatch(EcmaJson.ToElement(action), battle.Revision).Accepted
                            && EcmaJson.DeepEquals(lit, battle.Snapshot()), "Re-lighting must reproduce the same settlement.");
                    }
                }

                if (index == actions.Count / 2)
                {
                    var reloaded = new GrayFlagCampaign(rules, definition, levels);
                    reloaded.Load(campaign.Save());
                    Check(EcmaJson.DeepEquals(battle.Snapshot(), reloaded.Battle!.Snapshot()),
                        $"{choice} midpoint save must preserve the complete battle.");
                    campaign = reloaded;
                }
            }

            if (file == "c01-lower-victory")
            {
                Check(actions.OfType<JsonObject>().Where(order => order["kind"]!.GetValue<string>() == "command"
                    && order["unit"]!.GetValue<int>() == 3)
                    .Select(order => order["path"]!.AsArray().OfType<JsonObject>().Select(TacticalQueries.Position).ToArray())
                    .Any(path => path.Zip(path.Skip(1)).Any(edge => edge.First == new Coord(9, 15)
                        && edge.Second == new Coord(10, 15))),
                    "The optional lower approach includes Elin's actual river crossing.");
            }
            var state = campaign.Battle!.Snapshot();
            Check(StateDigest.Hash(state) == (answer ? "e8776f39" : route["finalStateHash"]!.GetValue<string>())
                && state["conclusion"]?["objective"]?.GetValue<string>() == "primary"
                && campaign.BattleSummary().Outcome == "victory", $"{choice} must win by the authored primary objective.");
            if (answer)
                Check(Vanguard(state).VisibleUnitTargetCells.Count == 0, "Concluded battle has no active frontline discovery cells.");
            var summary = campaign.BattleSummary().Summary;
            var openingHealth = campaign.OpeningRosterHealth();
            campaign.FinishBattle();
            var roster = CampaignRosterResult.Create(text, presentation.IdentityNameKeys, openingHealth, EcmaJson.ToElement(campaign.Snapshot()));
            Check(roster.Rows.Select(row => row.Id).SequenceEqual(new[] { "laiya", "torren", "elin" }),
                "Battle result includes only the three deployed persistent characters, never the story guest or reserve.");
            var survivor = roster.Rows.Single(row => row.Id == (file == "c01-rush-victory" ? "torren" : "laiya"));
            var expectedOpening = file == "c01-rush-victory" ? 73 : 100;
            var expectedSettled = file == "c01-lower-victory" ? 100 : 51;
            var unit = campaign.Snapshot()["roster"]![survivor.Id]!;
            Check(survivor.Opening == text.Format("ui.result.roster_opening", expectedOpening)
                && survivor.Settled == text.Format("ui.staging.available_status", expectedSettled, EcmaJson.ToElement(unit).GetProperty("rank").GetDouble()),
                $"{choice} result must expose actual carried health and rank, not the raw marker list.");
            GD.Print($"C01_ROSTER_RESULT {choice}: {string.Join("; ", roster.Rows.Select(row => $"{row.Name}: {row.Opening} -> {row.Settled}"))}");
            Check(campaign.Node()["id"]!.GetValue<string>() == "aftermath-01", $"{choice} must reach the matching-orders aftermath.");
            var context = NarrativeContext.FromCampaign(text, portraits, art, campaign.Snapshot());
            var line = NarrativeProjection.Story(aftermath, story.IdentityNameKeys, context, 0, false);
            Check((context.LastBattleSignals?.Count(id => id == "ferry_answered") ?? 0) == (answer ? 1 : 0)
                && line.Text == text.Format(answer ? "story.c01.aftermath-01.beat.opposing-border-orders.reply"
                    : "story.c01.aftermath-01.beat.opposing-border-orders.text"),
                "Settled history must answer the lamp exactly once, not for merely walking past it.");
            var reply = NarrativeProjection.Story(aftermath, story.IdentityNameKeys, context, 1, false);
            Check(reply.Text == text.Format(answer ? "story.c01.aftermath-01.beat.evidence-and-decision.reply"
                : "story.c01.aftermath-01.beat.evidence-and-decision.text"),
                "The captain's roll call must match the actual witness in the first line.");
            Check(line.Shell.Dusk && reply.Shell.Dusk && line.Shell.LanternLit == answer && reply.Shell.LanternLit == answer,
                "The field lamp and the illustrated landing must agree through both roll-call beats.");
            if (!answer && line.Shell.Art.Lantern is { } lantern)
            {
                // Projection-only boundary: the lamp can be lit even if there is no answering archer.
                var litAlone = context with { LastBattleSignals = [lantern.Signal] };
                var response = NarrativeProjection.Story(aftermath, story.IdentityNameKeys, litAlone, 0, false);
                var report = BattleResultScreen.SummaryShell(litAlone, summary.Chapter, twinHills: true);
                Check(report.Dusk && report.LanternLit && response.Shell.LanternLit && response.Text == line.Text,
                    "A lit but unanswered ferry must show light in the picture without manufacturing the witness's reply.");
                GD.Print("C01_LIT_WITHOUT_REPLY_PROJECTS_LIGHT_ONLY");
            }
            witnessSlot?.Invoke(definition, campaign.Snapshot());
            resultWitness?.Invoke(summary, BattleResultScreen.SummaryShell(context, summary.Chapter, twinHills: true), roster);
            GD.Print($"C01_FERRY_RESULT answer={answer} line={line.Text}");
            ReachOpening(campaign, "accept-truce", "c01-02");
            campaign.BeginBattle();
            Check(campaign.Battle!.Snapshot()["levelId"]!.GetValue<string>() == "c01-02", $"{choice} must carry into C02.");
            GD.Print($"C01_CAMPAIGN_ROUTE_OK choice={choice} orders={actions.Count} turn={state["turn"]} hash={StateDigest.Hash(state)}");
        }

        ObjectiveProgress Vanguard(JsonObject state)
        {
            var seen = engine.Space.VisibleTiles(state, 1);
            var visibleIds = state["units"]!.AsArray().OfType<JsonObject>().Where(unit => engine.Space.IsUnitVisible(state, 1, unit, seen))
                .Select(unit => unit["id"]!.GetValue<int>()).ToHashSet();
            return engine.Victory.Objectives(state, 1, visibleIds).Single(objective => objective.Id == "primary").Children
                .Single(objective => objective.Id == "secure-village").Children.Single(objective => objective.Id == "break-vanguard");
        }

        void AssertLocations(JsonObject state, IReadOnlyList<Coord> cells)
        {
            var objective = Vanguard(state);
            Check(objective.Facts.GetProperty("remaining").GetInt32() == cells.Count
                && objective.VisibleUnitTargetCells.SequenceEqual(cells),
                $"C01 must offer the exact live frontline cells ({string.Join(", ", cells)}).");
        }
    }

    private static void CheckFerryArrival(BattleEngine engine, GameText text, BattleText battleText, GrayFlagSession early, GrayFlagSession late)
    {
        const int elin = 3;
        const int answeringArcher = 10;
        const int campArcher = 12;
        var arrival = new BoardCell(11, 15);
        var earlyState = early.Snapshot();
        Check(StateDigest.Hash(earlyState) == "bd25245b" && EcmaJson.DeepEquals(earlyState, late.Snapshot()),
            "Ferry branches start from the same legal round-two battle.");
        TacticalRequest Plan(GrayFlagSession session, string variant)
        {
            var state = session.Snapshot();
            var events = session.Events.Count;
            var revision = session.Revision;
            var queries = session.GetTacticalQueries(70);
            var controls = new TacticalSelectionController(queries, ["attack"]);
            var actor = queries.Unit(elin)!;
            TacticalHudProjection Read() => session.ProjectHud(controls.Stamp, controls.Selection, controls.CursorHit, controls.InspectId, controls.Busy);
            var expected = text.Format("battle.hint.c01_01.ferry.arrival." + variant);
            Check(actor.At == new BoardCell(9, 15) && controls.Click(controls.Stamp, TacticalHit.Unit(actor.At, actor.Id)).Request is null
                && controls.Hover(controls.Stamp, TacticalHit.Ground(arrival)).Request is null && Read().Hint != expected,
                "Ordinary hover does not announce a ferry answer.");
            Check(controls.Click(controls.Stamp, TacticalHit.Ground(arrival)).Request is null && Read().Hint == expected
                && Read().Sections.Single(section => section.Key == "commands").Rows.Single(row => row.Key == "wait").Hint.StartsWith(expected, StringComparison.Ordinal),
                "Only the same confirmed landing describes the publicly known outcome actor, including its actual Wait.");
            controls.Back(controls.Stamp);
            Check(Read().Hint != expected && controls.Click(controls.Stamp, TacticalHit.Ground(arrival)).Request is null && Read().Hint == expected,
                "Cancel clears the pending hint; reselecting derives it again.");
            var request = controls.ChooseCommand(controls.Stamp, "wait").Request;
            Check(request is not null && EcmaJson.DeepEquals(state, session.Snapshot()) && events == session.Events.Count && revision == session.Revision
                && !HasSignal(session, "ferry_lit") && !HasSignal(session, "ferry_answered"),
                "Looking, selecting, or composing a wait must not light the lamp or produce an answer.");
            return request!;
        }
        static bool HasSignal(GrayFlagSession ss, string id) =>
            ss.Events.Any(value => value["type"]?.GetValue<string>() == "scenarioSignal" && value["signal"]?.GetValue<string>() == id);

        _ = Plan(early, "present");
        foreach (var raw in new[]
        {
            """{"kind":"command","unit":7,"path":[{"x":10,"y":10},{"x":11,"y":10},{"x":12,"y":10}],"command":{"ability":"attack","weapon":"c01.guard-spear","target":{"x":13,"y":10}}}""",
            """{"kind":"command","unit":6,"path":[{"x":8,"y":10},{"x":9,"y":10},{"x":10,"y":10},{"x":11,"y":10}],"command":{"ability":"attack","weapon":"c01.ranger-bow","target":{"x":13,"y":10}}}"""
        })
            Check(late.Dispatch(EcmaJson.ToElement(EcmaJson.Parse(raw)), late.Revision).Accepted, "Actual late-lamp combat order is illegal.");
        var departed = late.Snapshot();
        Check(departed["turn"]!.GetValue<int>() == earlyState["turn"]!.GetValue<int>()
            && TacticalQueries.UnitById(departed, answeringArcher) is null
            && late.GetTacticalQueries(71).Unit(campArcher) is { Visible: true }
            && late.Events.Any(value => value["type"]?.GetValue<string>() == "death" && value["unit"]!.GetValue<int>() == answeringArcher),
            "The actual same-turn branch removed only the answerer, not the other public archer.");
        var noAnswer = Plan(late, "departed");
        Check(late.Dispatch(noAnswer.Action!.Value, noAnswer.Stamp.Revision).Accepted && HasSignal(late, "ferry_lit") && !HasSignal(late, "ferry_answered"),
            "Only the real wait lights the lamp, and a departed actor does not answer.");
        Check(late.Undo(late.Revision).Accepted && EcmaJson.DeepEquals(departed, late.Snapshot()), "Undoing the lamp must return to the same late preview.");
        _ = Plan(late, "departed");
        Check(late.Undo(late.Revision).Accepted && TacticalQueries.UnitById(late.Snapshot(), answeringArcher) is not null,
            "Undoing the actual departure must restore the actor.");
        _ = Plan(late, "present");

        var neutral = text.Format("battle.hint.c01_01.ferry.arrival");
        var fog = earlyState.DeepClone().AsObject();
        fog["rules"]!["fog"] = true;
        var seen = engine.Space.VisibleTiles(fog, 1);
        var board = engine.Space.Board(fog);
        var hiddenAt = Enumerable.Range(0, fog["map"]!["tiles"]!.AsArray().Count).Where(index => !seen.Contains(index))
            .Select(board.CoordOf).First(cell => TacticalQueries.UnitAt(fog, cell) is null);
        var hidden = TacticalQueries.RequireUnit(fog, answeringArcher);
        hidden["x"] = hiddenAt.X;
        hidden["y"] = hiddenAt.Y;
        var missing = fog.DeepClone().AsObject();
        missing["units"]!.AsArray().Remove(TacticalQueries.RequireUnit(missing, answeringArcher));
        var fogDeparted = departed.DeepClone().AsObject();
        fogDeparted["rules"]!["fog"] = true;
        HashSet<int> Observe(JsonObject s)
        {
            var tiles = engine.Space.VisibleTiles(s, 1);
            return s["units"]!.AsArray().OfType<JsonObject>().Where(unit => engine.Space.IsUnitVisible(s, 1, unit, tiles))
                .Select(unit => unit["id"]!.GetValue<int>()).ToHashSet();
        }
        string? Instruction(JsonObject s) => battleText.ScenarioHints(s, 1, Observe(s)).Single().ArrivalInstruction;
        Check(!Observe(fog).Contains(answeringArcher) && Observe(fog).SetEquals(Observe(missing))
            && Instruction(fog) == neutral && Instruction(missing) == neutral && Instruction(fogDeparted) == neutral,
            "An indistinguishable fog actor, absence, or unproven old marker cannot disclose the answer.");
        missing["rules"]!["fog"] = false;
        Check(Instruction(missing) == neutral, "Bare absence, even from an open board, cannot assert a public departure.");
        GD.Print("C01_FERRY_ARRIVAL_KNOWLEDGE same_round=2 present=early departed=late unknown=neutral lamp_without_answer=1 undo=present");
    }

    private static void CheckOptionalDefense(BattleEngine engine, GameText text, GrayFlagCampaign campaign, JsonArray orders)
    {
        const string tactic = "c01.opening-hold-line";
        const string commander = "laiya-command";
        const string protection = "c01.opening-guarded";
        var battle = campaign.Battle!;
        var before = battle.Snapshot();
        var plan = engine.Support.PlanTactic(before, commander, tactic, new Coord(9, 9))!;
        Check(plan.AlliedUnitIds.SequenceEqual(new[] { 1, 3 }) && plan.ChangedUnitIds.SequenceEqual(plan.AlliedUnitIds),
            "The actual steady-route defensive choice protects Laiya and Elin.");
        var queries = battle.GetTacticalQueries(1);
        var control = new TacticalSelectionController(queries);
        Check(control.ChooseTactic(control.Stamp, commander + ":" + tactic).Status == TacticalInputStatus.Ready,
            "The defensive tactic is affordable and available through the same player controls.");
        var empty = engine.Support.TacticPlans(before, commander).First(candidate =>
            candidate.Tactic.Id == tactic && candidate.ChangedUnitIds.Count == 0
            && control.InteractiveCells.Contains(new(candidate.Target.X, candidate.Target.Y)));
        control.Hover(control.Stamp, TacticalHit.Ground(new(empty.Target.X, empty.Target.Y)));
        var emptyHud = battle.ProjectHud(control.Stamp, control.Selection, control.CursorHit, control.InspectId, control.Busy);
        Check(emptyHud.Sections.Single(section => section.Key == "forecast").Rows.Single(row => row.Key == "tactic-changes").Label
            == text.Format("ui.hud.tactic.no_change"), "An actual empty legal center warns before spending points.");
        var center = TacticalHit.Ground(new(plan.Target.X, plan.Target.Y));
        control.Hover(control.Stamp, center);
        var hud = battle.ProjectHud(control.Stamp, control.Selection, control.CursorHit, control.InspectId, control.Busy);
        var forecast = hud.Sections.Single(section => section.Key == "forecast");
        Check(forecast.Rows.Single(row => row.Key == "tactic-changes").Label == text.Format("ui.hud.tactic.changed", 2, 2)
            && forecast.Rows.Single(row => row.Key == "tactic-effects").Label.Contains(text.Format("ui.hud.tactic.defense_bonus", "+15"), StringComparison.Ordinal)
            && EcmaJson.DeepEquals(before, battle.Snapshot()), "Selection discloses actual recipients and authored defense bonus without committing.");
        var request = control.Click(control.Stamp, center).Request
            ?? throw new InvalidOperationException("Legal defensive center did not generate a tactic order.");
        Check(battle.Dispatch(request.Action!.Value, battle.Revision).Accepted, "Explicit defensive tactic dispatch failed.");
        var guarded = battle.Snapshot();
        double Points(JsonObject state) => EcmaJson.ToElement(TacticalQueries.Player(state, 1)["resources"]!["command_points"]!["current"]).GetDouble();
        Check(Points(before) - Points(guarded) == 2 && plan.ChangedUnitIds.All(id =>
            TacticalQueries.RequireUnit(guarded, id)["statuses"]!.AsArray().Any(status => status!["id"]!.GetValue<string>() == protection)),
            "Committed order spends two points and grants the predicted protection.");

        for (var index = 45; index < 52; index++)
            CommitRecorded(orders[index]!.AsObject());
        var enemy = orders[52]!.AsObject();
        before = battle.Snapshot();
        var destination = TacticalQueries.Position(enemy["path"]!.AsArray()[^1]!.AsObject());
        var target = TacticalQueries.Position(enemy["command"]!["target"]!.AsObject());
        var weapon = enemy["command"]!["weapon"]!.GetValue<string>();
        var attacker = enemy["unit"]!.GetValue<int>();
        var protectedForecast = engine.Combat.PreviewAttack(before, attacker, destination, target, weapon).PrimaryUnit!;
        var unprotected = before.DeepClone().AsObject();
        Check(engine.Combat.Effects.RemoveStatus(TacticalQueries.RequireUnit(unprotected, 1), protection, null),
            "The actual later attack still finds Laiya under protection.");
        var unprotectedForecast = engine.Combat.PreviewAttack(unprotected, attacker, destination, target, weapon).PrimaryUnit!;
        Check(protectedForecast.DamageRecipient == 1 && unprotectedForecast.DamageRecipient == 1
            && protectedForecast.Strike.Damage == 54 && unprotectedForecast.Strike.Damage == 65,
            "Detached same-state comparison isolates the authored status's direct damage benefit.");
        var eventOffset = battle.Events.Count;
        CommitRecorded(enemy);
        Check(battle.Events.Skip(eventOffset).Any(value => value["type"]!.GetValue<string>() == "attack"
            && value["defender"]!.GetValue<int>() == 1 && EcmaJson.ToElement(value["damage"]).GetDouble() == protectedForecast.Strike.Damage),
            "Actual live enemy attack consumes the same canonical forecast.");

        for (var step = 0; !battle.IsConcluded && step < 400; step++)
            CommitRecorded(engine.Ai.ChooseAction(battle.Snapshot()));
        var final = battle.Snapshot();
        Check(battle.IsConcluded && campaign.BattleSummary().Outcome == "victory"
            && final["conclusion"]?["objective"]?.GetValue<string>() == "primary", "Defensive alternative must also permit a legal primary victory.");
        GD.Print($"C01_OPTIONAL_DEFENSE_OK: same-state direct damage 65 -> 54; victory turn={final["turn"]}, hash={StateDigest.Hash(final)}");

        void CommitRecorded(JsonObject order)
        {
            if (battle.IsComputerTurn)
                Check(EcmaJson.DeepEquals(engine.Ai.ChooseAction(battle.Snapshot()), order)
                    && battle.AdvanceComputerStep() is { Committed: true }, "Defensive branch must use the live opponent.");
            else
                Check(battle.Dispatch(EcmaJson.ToElement(order), battle.Revision).Accepted, "Defensive branch rejected a legal player order.");
        }
    }

    private static void CheckOptionalSupport(GrayFlagCampaign campaign, JsonObject finalOrder)
    {
        var battle = campaign.Battle!;
        var queries = battle.GetTacticalQueries(1);
        var selection = new TacticalSelectionController(queries);
        var healer = queries.Unit(4)!;
        selection.Click(queries.Stamp, TacticalHit.Unit(healer.At, healer.Id));

        var option = queries.MoveStops(healer.Id)
            .SelectMany(at => queries.CommandsAt(healer.Id, at).Where(command => command.Ability == "heal")
                .SelectMany(command => command.TargetSubjects.Select(target => (At: at, Target: target))))
            .First(candidate => candidate.Target.UnitId == 7);
        var before = battle.Snapshot();
        var recipient = TacticalQueries.RequireUnit(before, 7);
        Check(recipient["key"]!.GetValue<string>() == "ridge-guard" && recipient["hp"]!.GetValue<double>() == 52,
            "Rush support branch must reach the real wounded guard.");
        selection.Hover(queries.Stamp, TacticalHit.Ground(option.At));
        Check(selection.Overlay().Helpful.Contains(option.Target.Cell), "Movement hover previews the real wounded ally.");
        selection.Click(queries.Stamp, TacticalHit.Ground(option.At));
        Check(selection.Overlay().Helpful.Contains(option.Target.Cell) && EcmaJson.DeepEquals(before, battle.Snapshot()),
            "Pinned support preview must remain accurate without spending the actor's turn.");

        var order = selection.ChooseCommand(queries.Stamp, "heal").Request
            ?? throw new InvalidOperationException("The sole legal support recipient should dispatch only after explicit choice.");
        Check(battle.Dispatch(order.Action!.Value, battle.Revision).Accepted
            && TacticalQueries.RequireUnit(battle.Snapshot(), 7)["hp"]!.GetValue<double>() == 82,
            "The optional support action must actually restore 30 HP.");
        Check(battle.Dispatch(EcmaJson.ToElement(finalOrder), battle.Revision).Accepted
            && campaign.BattleSummary().Outcome == "victory",
            "One extra legal support action must still permit the original capture victory.");
        GD.Print("C01_OPTIONAL_SUPPORT_OK: wounded guard 52 -> 82 HP; original capture victory remains viable.");
    }

    private static void ReachOpening(GrayFlagCampaign campaign, string choice, string levelId)
    {
        for (var step = 0; step < 48; step++)
        {
            var node = campaign.Node();
            switch (node["type"]!.GetValue<string>())
            {
                case "battle":
                    Check(node["level"]!.GetValue<string>() == levelId, $"Expected campaign level {levelId}.");
                    return;
                case "story":
                    campaign.Advance();
                    break;
                case "choice":
                    campaign.Choose(choice);
                    break;
                default:
                    throw new InvalidOperationException($"Unexpected campaign node before {levelId}: {node}.");
            }
        }
        throw new InvalidOperationException($"Campaign did not reach {levelId}.");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private static void Run(BattleEngine engine, JsonObject level)
    {
        int passed = 0;
        IEnumerable<JsonObject> Units(JsonObject s) => s["units"]!.AsArray().Select(x => x!.AsObject());
        string Key(JsonObject u) => u["key"]!.GetValue<string>();
        void Require(bool yes, string name)
        {
            if (!yes)
                throw new InvalidOperationException(name);
            GD.Print("CONTRACT_PASS " + name);
            passed++;
        }
        string Status(JsonObject s, string id) => s["players"]!.AsArray()[0]!["objectiveStates"]![id]!["status"]!.GetValue<string>();
        void Kill(JsonObject s, Func<JsonObject, bool> target)
        {
            foreach (var u in Units(s).Where(target).ToArray())
                engine.Combat.Damage.Resolve(s, u["id"]!.GetValue<int>(), u["hp"]!.GetValue<double>(), false, _ => new JsonObject { ["type"] = "testDamage" }, _ => { });
        }
        bool Vanguard(JsonObject u) => new[] { "vanguard-1", "vanguard-2", "vanguard-archer" }.Contains(Key(u));
        var objectiveCell = level["scenario"]!["zones"]!.AsArray().OfType<JsonObject>()
            .Single(zone => zone["id"]!.GetValue<string>() == "central-village")["cells"]![0]!.AsObject();
        var objectiveX = objectiveCell["x"]!.GetValue<int>();
        var objectiveY = objectiveCell["y"]!.GetValue<int>();
        var objectiveIndex = objectiveY * level["width"]!.GetValue<int>() + objectiveX;
        void Own(JsonObject s, int owner) => s["map"]!["owners"]![objectiveIndex] = owner;
        var s = engine.CreateState(level);
        Own(s, 1);
        Require(engine.Victory.Evaluate(s, _ => { }) is null, "capture alone does not win");
        Require(Status(s, "village-control") == "completed", "control observes completed ownership");
        Own(s, 2);
        Kill(s, Vanguard);
        Require(engine.Victory.Evaluate(s, _ => { }) is not null, "documented existing control latch survives recapture");
        s = engine.CreateState(level);
        Kill(s, Vanguard);
        Require(engine.Victory.Evaluate(s, _ => { }) is null, "three vanguard alone do not win");
        Own(s, 1);
        Require(engine.Victory.Evaluate(s, _ => { }) is { Kind: "objectiveCompleted", Team: 1, Objective: "primary" }, "capture and three vanguard suffice");
        Require(Units(s).Any(u => Key(u) == "vanguard-cain") && Units(s).Any(u => Key(u) == "camp-bow"), "Cain and optional watch enemy can survive victory");
        s = engine.CreateState(level);
        Kill(s, u => u["owner"]!.GetValue<int>() == 2);
        var clear = engine.Victory.Evaluate(s, _ => { });
        Require(clear is { Kind: "lastTeamRemaining", Team: 1 }, "all enemy clearance is existing alternate victory");
        Require(Status(s, "village-control") == "active", "all enemy removal does not fabricate village control");
        s = engine.CreateState(level);
        Own(s, 1);
        Kill(s, u => Vanguard(u) || Key(u) == "campaign-laiya");
        engine.Victory.Evaluate(s, _ => { });
        Require(Status(s, "primary") == "failed", "Laiya failure dominates objective completion");
        s = engine.CreateState(level);
        Kill(s, u => Key(u) == "ridge-guard");
        // Detached scenario fixture supplies the death count normally owned by ActionExecutionContext.
        s["scenario"]!["eventCounts"]!["death"] = 1;
        var events = new List<JsonObject>();
        engine.Scenarios.Run(s, "afterAction", events.Add);
        Require(events.All(e => e["signal"]?.GetValue<string>() != "found_matching_orders"), "friendly death cannot reveal matching orders");
        var regression = level.DeepClone().AsObject();
        regression["scenario"]!["triggers"] = JsonNode.Parse("""
            [{"id":"matching-orders","timing":"afterAction",
              "condition":{"type":"eventCount","event":"death","op":"gte","value":1},
              "effects":[{"type":"emitSignal","signal":"found_matching_orders"}]}]
            """);
        var oldTrigger = engine.CreateState(regression);
        oldTrigger["scenario"]!["eventCounts"]!["death"] = 1;
        var oldEvents = new List<JsonObject>();
        engine.Scenarios.Run(oldTrigger, "afterAction", oldEvents.Add);
        Require(oldEvents.Any(e => e["signal"]?.GetValue<string>() == "found_matching_orders"),
            "death-count fixture detects the removed matching-orders trigger");
        var fixture = level.DeepClone().AsObject();
        var actor = fixture["units"]!.AsArray().Select(x => x!.AsObject()).Single(u => Key(u) == "campaign-torren");
        actor["x"] = objectiveX;
        actor["y"] = objectiveY;
        actor["hp"] = 49;
        var battle = engine.CreateBattle(fixture);
        var before = battle.Snapshot();
        var torren = Units(before).Single(u => Key(u) == "campaign-torren");
        Require(before["map"]!["owners"]![objectiveIndex]!.GetValue<int>() == 0, "standing on village is not capture");
        battle.Dispatch(new JsonObject { ["kind"] = "command", ["unit"] = torren["id"]!.DeepClone(), ["path"] = new JsonArray(new JsonObject { ["x"] = objectiveX, ["y"] = objectiveY }), ["command"] = new JsonObject { ["ability"] = "capture" } });
        var partial = battle.Snapshot();
        GD.Print("CAPTURE owner=" + partial["map"]!["owners"]![objectiveIndex] + " progress=" + partial["map"]!["captureProgress"]![objectiveIndex]);
        Require(partial["map"]!["owners"]![objectiveIndex]!.GetValue<int>() == 0, "partial capture does not transfer owner");
        Require(Status(partial, "village-control") == "active", "incomplete progressive capture stays active");
        GD.Print($"CONTRACTS {passed} passed");
    }
}
