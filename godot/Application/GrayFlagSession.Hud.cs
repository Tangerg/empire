using System.Text.Json.Nodes;
using Empire.Core;
using Empire.Core.Combat;
using Empire.Core.Determinism;
using Empire.Core.Geometry;
using Empire.Core.Lifecycle;
using Empire.Core.Orders;
using Empire.Core.Resources;
using Empire.Core.Tactics;
using Empire.Presentation;
using Empire.Presentation.Feedback;
using Empire.Presentation.Tactical;

namespace Empire.Application;

public sealed partial class GrayFlagSession
{
    private (long Revision, JsonObject State)? hudReadState;

    public TacticalHudProjection ProjectHud(TacticalStamp stamp, TacticalSelection selection, TacticalHit? cursorHit, int? inspectId, bool busy,
        TacticalMoveReadout? move = null, bool routeCaption = false)
    {
        if (stamp.Revision != revision)
            throw new DomainInvariantException("HUD projection belongs to a stale session revision.");
        var cursor = cursorHit?.Cell;
        // Query collaborators borrow this detached revision read-only. Publish it only after
        // a complete projection, so a failing query cannot leave a partially changed cache.
        var cached = hudReadState;
        hudReadState = null;
        var state = cached is { } previous && previous.Revision == stamp.Revision
            ? previous.State : battle.Snapshot();
        var sections = new List<TacticalHudSection>();
        var current = TacticalQueries.Player(state, N(state, "currentPlayer"));
        var human = S(current, "controller") == "human";
        var visible = VisibleUnitIds(state, Viewer(state));
        JsonObject? VisibleHit(TacticalHit? hit)
        {
            if (hit is not { Kind: TacticalHitKind.Unit, UnitId: { } id } || !visible.Contains(id))
                return null;
            var unit = TacticalQueries.UnitById(state, id);
            return unit is not null && TacticalQueries.Position(unit) == new Coord(hit.Cell.X, hit.Cell.Y) ? unit : null;
        }
        var cursorUnit = VisibleHit(cursorHit);
        var forecastHit = selection.PreviewTarget ?? cursorHit;
        var forecastUnit = VisibleHit(forecastHit);
        var selected = selection.UnitId is { } selectedId && visible.Contains(selectedId) ? TacticalQueries.UnitById(state, selectedId) : null;
        var commandable = human && selected is not null && engine.Turns.MayAct(state, selected) ? selected : null;
        var formations = commandable is null ? [] : engine.Progression.Formations.Options(state, commandable);
        // A pending order keeps its acting unit pinned; the forecast owns target inspection.
        var inspect = selected ?? (inspectId is { } iid && visible.Contains(iid) ? TacticalQueries.UnitById(state, iid) : null);
        void Section(string key, string title, IEnumerable<TacticalHudRow> rows)
        {
            var values = rows.ToArray();
            if (values.Length > 0)
                sections.Add(new(key, title, System.Array.AsReadOnly(values)));
        }
        TacticalHudRow Pick(string key,
            string label,
            TacticalHudIntentKind kind,
            string? argument = null,
            int? unit = null,
            string hint = "",
            bool enabled = true,
            bool active = false) =>
            new(key, label, hint, enabled, active, new(stamp, kind, argument, unit, Context: selection.Context));
        TacticalHudRow Action(string key, string label, JsonObject action, string hint = "", bool enabled = true, bool active = false) =>
            new(key, label, hint, enabled, active, new(stamp, TacticalHudIntentKind.Action, Action: EcmaJson.ToElement(action)));
        TacticalHudPortrait UnitIcon(JsonObject unit)
        {
            var team = state["players"]!.AsArray().OfType<JsonObject>()
                .FirstOrDefault(player => N(player, "id") == N(unit, "owner"));
            return new(
                S(unit, "type"),
                unit["key"] is null ? null : S(unit, "key"),
                team is not null ? S(team, "color") : "#999999");
        }
        string Name(JsonObject unit) => unitNames.Name(EcmaJson.ToElement(unit));
        string Accounts(string kind, JsonObject holder, string? weapon = null) =>
            string.Join(" · ", engine.Resources.Accounts(new(kind, holder, weapon)).Select(account =>
            {
                var quantity = account.Current is null
                    ? "∞"
                    : account.Capacity is null
                        ? F(account.Current.Value)
                        : $"{F(account.Current.Value)}/{F(account.Capacity.Value)}";
                return $"{contentText.ResourceName(account.Resource)} {quantity}";
            }));
        string Costs(IEnumerable<BattleResources.Cost> costs)
        {
            var amounts = string.Join(" · ", costs.Select(cost => $"{contentText.ResourceName(cost.Resource)} {F(cost.Amount)}"));
            return amounts.Length == 0 ? text.Format("ui.hud.none") : amounts;
        }
        string Amounts(JsonNode? amounts) => Costs((amounts as JsonArray ?? new()).OfType<JsonObject>()
            .Select(cost => new BattleResources.Cost(S(cost, "resource"), D(cost, "amount"))));
        string TacticRange(TacticOption option) => option.TargetMode == "self"
            ? text.Format("ui.hud.tactic.self") : text.Format("ui.hud.tactic.range", F(option.Range));
        PlannedEffectDescription TacticEffect(System.Text.Json.JsonElement effect)
        {
            var description = tacticEffectText.Describe(effect);
            if (!effect.GetProperty("type").ValueEquals("addStatus")
                || Definition("statuses", effect.GetProperty("status").GetString()!)["modifiers"]?["defenseDelta"] is not { } defense
                || Number(defense) == 0)
                return description;
            var bonus = Signed(Math.Round(Number(defense) * 100, 2));
            return description with
            {
                Compact = description.Compact + " · " + text.Format("ui.hud.tactic.defense_bonus", bonus),
                Detail = description.Detail + "\n" + text.Format("ui.hud.tactic.defense_bonus_detail", bonus)
            };
        }
        string TacticHint(TacticOption option) => string.Join("\n", new[]
        {
            Costs(option.Costs), TacticRange(option), text.Format("ui.hud.tactic.radius", F(option.Radius))
        }.Concat(option.Effects.Select(effect => TacticEffect(effect).Detail)));

        string IncomeHint()
        {
            if (N(current, "id") != Viewer(state))
                return "";
            var income = engine.Income.Plan(state, N(current, "id"));
            var subject = new BattleResources.Subject("player", current);
            string GrantAmounts(IEnumerable<BattleResources.Amount> grants) => Costs(engine.Resources.Totals(grants)
                .Where(amount => amount.Value > 0 && engine.Resources.HasAccount(subject, amount.Resource))
                .Select(amount => new BattleResources.Cost(amount.Resource, amount.Value)));
            var grantSources = new List<string>();
            if (income.Base.Grants.Count > 0)
                grantSources.Add(text.Format("ui.hud.round_income_base", GrantAmounts(income.Base.Grants)));
            foreach (var commander in income.Commanders.Where(commander => commander.Grants.Count > 0))
            {
                var unit = TacticalQueries.RequireUnit(state, commander.UnitId);
                grantSources.Add(text.Format("ui.hud.round_income_source", Name(unit), GrantAmounts(commander.Grants)));
            }
            foreach (var site in income.Sites)
            {
                var title = contentText.Name(ContentTextKind.Terrain, site.TerrainId);
                grantSources.Add(text.Format("ui.hud.round_income_source", $"{title} ({site.At.X},{site.At.Y})", GrantAmounts(site.Grants)));
            }
            var hint = text.Format("ui.hud.round_income_expected", GrantAmounts(income.NominalGrants));
            if (grantSources.Count > 0)
                hint += "\n" + string.Join("\n", grantSources);
            return hint;
        }
        Section("crown",
            battleText.LevelTitle(S(state, "levelId")),
            new[] { new TacticalHudRow("turn",
                text.Format("ui.hud.turn",
                    state["rules"]?["turnLimit"] is { } limit && Number(limit) != 0 ? text.Format("ui.hud.turn_limit",
                        D(state, "turn"),
                        Number(limit)) : F(D(state, "turn")),
                    battleText.PlayerName(S(state, "levelId"), N(current, "id")),
                    text.Format(human ? "ui.hud.human_turn" : "ui.hud.computer_turn"))),
                new("accounts", Accounts("player", current), Hint: IncomeHint()) });
        if (state["turnOrder"]?["activeUnit"] is not null)
            Section("initiative",
                text.Format("ui.hud.initiative"),
                engine.Turns.Preview(state, 6).Select((id, index) => new TacticalHudRow($"actor:{index}",
                        Name(TacticalQueries.UnitById(state, id)!),
                        Selected: index == 0 && id == N(state["turnOrder"]!.AsObject(), "activeUnit"),
                        UnitIcon: UnitIcon(TacticalQueries.UnitById(state, id)!))));
        Section("casts",
            text.Format("ui.hud.casts"),
            engine.Combat.ActiveCasts(state).Select((cast, index) => new TacticalHudRow($"cast:{index}",
                text.Format("ui.hud.cast", contentText.Name(ContentTextKind.Weapon, cast.Weapon), cast.Target.X, cast.Target.Y, cast.Remaining),
                text.Format("ui.hud.progress", Pct(cast.Progress)),
                Gauge: new(cast.Progress, 1))));
        var objectivePlayer = state["players"]!.AsArray().OfType<JsonObject>()
            .FirstOrDefault(player => S(player, "controller") == "human") ?? state["players"]![0]!.AsObject();
        var objectiveOwner = N(objectivePlayer, "id");
        IEnumerable<TacticalHudRow> ObjectiveRows(Empire.Core.Objectives.ObjectiveProgress objective, bool root = true, bool spatialAvailable = true)
        {
            if (objectivePlayer["objectiveStates"]?[objective.Id]?["hidden"]?.GetValue<bool>() == true)
                yield break;
            spatialAvailable &= objective.Status == "active";
            var description = battleText.ObjectiveDescription(S(state, "levelId"), Viewer(state), objective);
            var progress = battleText.ObjectiveProgress(objective);
            var locateUnits = battleText.LocatesVisibleObjectiveUnits(S(state, "levelId"), objectiveOwner, objective.Id);
            var publicTargets = locateUnits ? objective.VisibleUnitTargetCells : objective.TargetCells;
            var cells = spatialAvailable && publicTargets.Count > 0 && (!locateUnits || !busy && S(state, "phase") == "playing")
                ? System.Array.AsReadOnly(publicTargets.Select(cell => new BoardCell(cell.X, cell.Y)).ToArray()) : null;
            TacticalHudRow LocatedRow(string key, string label, bool completed = false) => new(key,
                cells is null ? label : text.Format("ui.hud.objective_locate_label", label),
                Hint: cells is null ? "" : text.Format("ui.hud.objective_locate_hint"),
                Selected: completed,
                Intent: cells is null ? null : new(stamp, TacticalHudIntentKind.FocusObjective, key),
                TargetCells: cells,
                DisclosedOnly: locateUnits);
            if (spatialAvailable && battleText.ObjectiveFailureDescription(S(state, "levelId"), Viewer(state), objective) is { } failure)
                yield return LocatedRow($"failure:{objective.Id}", text.Format("ui.hud.objective_failure", failure));
            if (objective.Children.Count == 0)
            {
                var label = text.Format("ui.hud.objective_task", description, progress);
                yield return LocatedRow(objective.Id, label, objective.Status == "completed");
            }
            else
            {
                // Wrappers (such as failOn) have one child even when that child
                // aggregates several tasks. Suppress only genuinely single-task progress.
                var tasks = objective;
                while (tasks.Children.Count == 1)
                    tasks = tasks.Children[0];
                if (root && tasks.Children.Count > 1)
                    // Settled, cancelled and inactive assessments have no counters.
                    // Only an active aggregate owns the displayed progress facts.
                    yield return new(objective.Id, progress, description, Gauge: tasks is { Kind: "all", Status: "active" }
                        ? new(tasks.Facts.GetProperty("completed").GetDouble(), tasks.Facts.GetProperty("total").GetDouble()) : null);
                foreach (var child in objective.Children)
                    foreach (var row in ObjectiveRows(child, false, spatialAvailable))
                        yield return row;
            }
        }
        var stops = battleText.ScenarioHints(state, Viewer(state), visible);
        var landing = selection is { Kind: TacticalSelectionKind.Destination or TacticalSelectionKind.Target, Destination: { } stop }
            ? stops.FirstOrDefault(h => !h.IsCompleted && h.WaitLabel is not null && h.Cells.Contains(new Coord(stop.X, stop.Y)))
            : null;
        var arrivalInstruction = landing?.ArrivalInstruction ?? landing?.Instruction;
        IEnumerable<TacticalHudRow> ScenarioHintRows()
        {
            foreach (var hint in stops)
            {
                var key = $"scenario-hint:{hint.Trigger}";
                var board = engine.Space.Board(state);
                var visibleCells = engine.Space.VisibleTiles(state, Viewer(state));
                var active = !hint.IsCompleted && !busy && S(state, "phase") == "playing"
                    && hint.Cells.All(cell => visibleCells.Contains(board.IndexOf(cell)));
                var cells = active ? System.Array.AsReadOnly(hint.Cells.Select(cell => new BoardCell(cell.X, cell.Y)).ToArray()) : null;
                yield return new(key,
                    hint.IsCompleted ? hint.Completed : cells is null ? hint.Title : text.Format("ui.hud.objective_locate_label", hint.Title),
                    Hint: hint.IsCompleted ? "" : hint.Instruction,
                    Selected: hint.IsCompleted,
                    Intent: cells is null ? null : new(stamp, TacticalHudIntentKind.FocusObjective, key),
                    TargetCells: cells);
                if (!hint.IsCompleted)
                    yield return new($"{key}:instruction", hint.Instruction);
                else if (hint.Outcome is { } outcome)
                    yield return new($"{key}:outcome", outcome);
            }
        }
        Section("objectives",
            text.Format("battle.objective.heading"),
            engine.Victory.Objectives(state, objectiveOwner, visible).SelectMany(objective => ObjectiveRows(objective)).Concat(ScenarioHintRows()));
        Section("roster",
            text.Format("ui.hud.roster"),
            state["players"]!.AsArray().OfType<JsonObject>().Select(player => new TacticalHudRow($"player:{player["id"]}",
                text.Format("ui.hud.player_forces",
                    battleText.PlayerName(S(state, "levelId"), N(player, "id")),
                    state["units"]!.AsArray().OfType<JsonObject>().Count(unit => N(unit, "owner") == N(player, "id")),
                    Accounts("player", player)))));
        if (S(state, "phase") == "deployment" && human)
        {
            Section("deployment",
                text.Format("ui.hud.deployment"),
                engine.Deployment.Roster(state)!.Units.Select(unit => Pick($"deploy:{unit["id"]}",
                    $"{Name(unit)} {unit["x"]},{unit["y"]}",
                    TacticalHudIntentKind.DeployPick,
                    unit: N(unit, "id"),
                    enabled: !busy,
                    active: selection.UnitId == N(unit, "id"))));
            if (selected is not null && cursorUnit is not null && cursor is { } deploymentCursor)
            {
                var swap = engine.Deployment.Spots(state, selected).FirstOrDefault(spot => spot.At == new Coord(deploymentCursor.X, deploymentCursor.Y))?.Swaps;
                if (swap is not null && N(swap, "id") == N(cursorUnit, "id"))
                    Section("swap",
                        text.Format("ui.hud.deployment_swap"),
                        new[] { new TacticalHudRow("swap", text.Format("ui.hud.swap_hint", Name(swap))) });
            }
        }
        else if (selection.Kind is TacticalSelectionKind.Target or TacticalSelectionKind.Tactic or TacticalSelectionKind.Disembark)
            Section("target",
                text.Format("ui.hud.choose_target"),
                TargetOrders());
        else if (!busy && selection.Kind == TacticalSelectionKind.Destination && selected is not null && selection.Destination is { } destination)
            Section("commands", text.Format("ui.hud.commands"), Commands(selected, new(destination.X, destination.Y)));
        else if (!busy && selection.Kind == TacticalSelectionKind.Unit && commandable is not null)
            Section("commands", text.Format("ui.hud.origin_commands"), Commands(commandable, TacticalQueries.Position(commandable)));

        IEnumerable<TacticalHudRow> TargetOrders()
        {
            if (!busy && human && selection.Kind == TacticalSelectionKind.Target
                && selection.PreviewTarget is { } subject
                && selection.TargetSubjects.Any(candidate => candidate.Accepts(subject))
                && (subject.Kind != TacticalHitKind.Unit || forecastUnit is not null))
            {
                var confirm = Pick("confirm-preview", text.Format("ui.hud.confirm_preview"), TacticalHudIntentKind.ConfirmPreview,
                    hint: text.Format("ui.hud.confirm_preview_hint"));
                yield return confirm with { Intent = confirm.Intent! with { Target = subject } };
            }
            yield return Pick("cancel", text.Format("ui.hud.cancel_shortcut"), TacticalHudIntentKind.Back);
        }

        IEnumerable<TacticalHudRow> Commands(JsonObject actor, Coord at)
        {
            var observed = PlayerCombatState(stamp.Revision, state, visible);
            foreach (var command in engine.CommandsAt(observed, TacticalQueries.RequireUnit(observed, N(actor, "id")), at))
            {
                var label = contentText.CommandName(command);
                var hint = contentText.CommandHint(command);
                if (command.Ability == "capture" && engine.Support.PlanCapture(state, actor, at) is { } capture)
                {
                    label = capture.Captured
                        ? text.Format("ui.hud.capture_complete_label", label)
                        : text.Format("ui.hud.capture_progress_label", label, F(capture.Progress), F(capture.Required));
                    hint += "\n" + text.Format("ui.hud.capture_plan_hint", F(capture.Contribution), F(capture.Progress), F(capture.Required));
                }
                if (command.Ability == "wait")
                {
                    // A stop is not a new ability. Keep its real order key and
                    // all other wait effects, but show the choice before spending it.
                    if (landing?.WaitLabel is { } arrival)
                    {
                        label = arrival;
                        hint = arrivalInstruction + "\n" + hint;
                    }
                    var recovery = engine.Refresh.PreviewRecovery(state, N(actor, "id"), at);
                    if (recovery > 0) hint += "\n" + text.Format("ui.hud.site_recovery_preview", F(recovery));
                }
                yield return Pick(command.Key, label, TacticalHudIntentKind.Command, command.Key, hint: hint) with
                {
                    Icon = command.Ability == "wait" && landing is not null ? "arrival:" + landing.Trigger
                        : command.Weapon is { } id ? "weapon:" + id : "ability:" + command.Ability
                };
            }
            yield return Pick("cancel", text.Format("ui.hud.cancel_shortcut"), TacticalHudIntentKind.Back);
        }
        if (!busy && human && selection.Kind == TacticalSelectionKind.Idle && inspect is null && S(state, "phase") == "playing")
            Section("tactics",
                text.Format("ui.hud.tactics"),
                state["commanders"]!.AsArray().OfType<JsonObject>().SelectMany(commander => engine.Support.Tactics(state,
                    S(commander, "id")).Select(tactic => Pick($"{S(commander, "id")}:{tactic.Id}",
                        contentText.Name(ContentTextKind.Tactic, tactic.Id),
                        TacticalHudIntentKind.Tactic,
                        $"{S(commander, "id")}:{tactic.Id}",
                        hint: TacticHint(tactic)) with
                    {
                        Icon = "ability:" + tactic.Id
                    })));
        if (!busy && human && selection is { Kind: TacticalSelectionKind.Tactic, Commander: { } commanderId, Ability: { } tacticId }
            && engine.Support.Tactics(state, commanderId).FirstOrDefault(option => option.Id == tacticId) is { } tactic)
        {
            var plan = engine.Support.PlanTactic(state, commanderId, tacticId,
                forecastHit is { } center ? new Coord(center.Cell.X, center.Cell.Y) : null);
            var effects = tactic.Effects.Select(TacticEffect).ToArray();
            var allies = plan?.AlliedUnitIds.Where(visible.Contains).Select(id => TacticalQueries.RequireUnit(state, id)).ToArray() ?? [];
            var names = string.Join(" · ", allies.Select(Name));
            var changed = plan?.ChangedUnitIds.Where(visible.Contains).ToHashSet() ?? [];
            var forecast = new List<TacticalHudRow>
            {
                new TacticalHudRow("tactic-area", text.Format("ui.hud.tactic.area_cost", F(tactic.Radius), Costs(tactic.Costs)), Hint: TacticHint(tactic)),
                new TacticalHudRow("tactic-effects", string.Join(" · ", effects.Select(effect => effect.Compact)),
                    Hint: string.Join("\n", effects.Select(effect => effect.Detail))),
                new TacticalHudRow("tactic-allies", plan is null ? text.Format("ui.hud.tactic.choose_center")
                    : text.Format("ui.hud.tactic.allies", plan.Target.X, plan.Target.Y, allies.Length), Hint: names)
            };
            var changeLabel = changed.Count == 0 ? text.Format("ui.hud.tactic.no_change")
                : text.Format("ui.hud.tactic.changed", changed.Count, allies.Length);
            if (plan is not null)
                forecast.Add(new("tactic-changes", changeLabel,
                    Hint: string.Join(" · ", allies.Where(ally => changed.Contains(N(ally, "id"))).Select(Name))));
            Section("forecast", contentText.Name(ContentTextKind.Tactic, tactic.Id), forecast);
            var details = new List<TacticalHudRow>
            {
                new("tactic-range", TacticRange(tactic)),
                new("tactic-radius", text.Format("ui.hud.tactic.radius", F(tactic.Radius))),
                new("tactic-cost", Costs(tactic.Costs))
            };
            details.AddRange(effects.Select((effect, index) => new TacticalHudRow($"tactic-effect:{index}", effect.Detail)));
            if (plan is not null)
            {
                details.Add(new("tactic-center", text.Format("ui.hud.tactic.allies", plan.Target.X, plan.Target.Y, allies.Length)));
                details.Add(new("tactic-changes", changeLabel));
                details.AddRange(allies.Select(ally => new TacticalHudRow($"tactic-ally:{N(ally, "id")}",
                    text.Format(changed.Contains(N(ally, "id")) ? "ui.hud.tactic.ally_changed" : "ui.hud.tactic.ally_unchanged", Name(ally)),
                    UnitIcon: UnitIcon(ally))));
            }
            details.Add(new("tactic-scope", text.Format("ui.hud.tactic.scope")));
            Section("forecast-details", text.Format("ui.hud.tactic.details"), details);
        }
        if (selection.Kind == TacticalSelectionKind.Target && selected is not null && selection.Weapon is null
            && forecastHit is { } recipientUnitHit && forecastUnit is { } recipientUnit
            && selection.TargetSubjects.Any(subject => subject.Accepts(recipientUnitHit)))
        {
            var maximum = D(Definition("units", S(recipientUnit, "type")), "maxHp");
            var hp = D(recipientUnit, "hp");
            var confirmedForecast = selection is { Ability: "heal", PreviewTarget: not null };
            var recovery = confirmedForecast ? engine.HealAmount(recipientUnit) : 0;
            Section("forecast", text.Format(confirmedForecast ? "ui.hud.forecast" : "ui.hud.choose_target"), new[]
            {
                new TacticalHudRow("recipient", Name(recipientUnit), UnitIcon: UnitIcon(recipientUnit)),
                confirmedForecast
                    ? new("heal-preview", text.Format("ui.hud.heal_preview", F(hp), F(hp + recovery), F(recovery)),
                        Gauge: new(hp + recovery, maximum, hp),
                        Impact: new(text.Format("ui.hud.exchange.recovery"), recovery > 0 ? "+" + F(recovery) : F(recovery)))
                    : new("hp", text.Format("ui.hud.health", hp, maximum), Gauge: new(hp, maximum))
            });
        }
        if (selection.Kind == TacticalSelectionKind.Target && selected is not null
            && selection.Weapon is { } weapon && forecastHit is { } targetHit
            && (targetHit.Kind != TacticalHitKind.Unit || forecastUnit is not null)
            && selection.TargetSubjects.Any(subject => subject.Accepts(targetHit)) && selection.Destination is { } from)
        {
            var target = targetHit.Cell;
            var defender = forecastUnit;
            var observed = PlayerCombatState(stamp.Revision, state, visible);
            var plan = engine.Combat.PreviewAttack(observed, N(selected, "id"), new(from.X, from.Y), new(target.X, target.Y), weapon);
            void AddCollateral(List<TacticalHudRow> rows)
            {
                var units = plan.UnitHits.Count(hit => visible.Contains(hit.Target)
                    && (targetHit.Kind != TacticalHitKind.Unit || !hit.Primary));
                var structures = plan.StructureHits.Count(hit => targetHit.Kind != TacticalHitKind.Object || !hit.Primary);
                if (units + structures > 0)
                    rows.Add(new("collateral", text.Format("ui.hud.collateral", units, structures)));
            }
            void AddHitEffects(List<TacticalHudRow> rows)
            {
                var hitEffects = new List<(string Phase, string Source, string Target, PlannedEffectDescription Description)>();
                void DescribeEffects(string phase, int sourceId, int targetId, IReadOnlyList<JsonObject> definitions)
                {
                    if (!visible.Contains(sourceId) || !visible.Contains(targetId))
                        return;
                    var sourceName = Name(TacticalQueries.RequireUnit(state, sourceId));
                    var targetName = Name(TacticalQueries.RequireUnit(state, targetId));
                    hitEffects.AddRange(definitions.Select(definition =>
                        (phase, sourceName, targetName, hitEffectText.Describe(EcmaJson.ToElement(definition)))));
                }
                foreach (var hit in plan.UnitHits)
                    DescribeEffects("attack", plan.Attacker, hit.Target, hit.Effects);
                if (plan.PrimaryUnit is { } exchange)
                    DescribeEffects("counter", exchange.Defender, plan.Attacker, plan.CounterEffects);
                if (plan.SupportAttack is { } extra)
                    DescribeEffects("support", extra.Attacker, extra.Target, extra.Effects);
                foreach (var group in hitEffects.GroupBy(effect => effect.Phase))
                {
                    var descriptions = group.ToArray();
                    var prominent = descriptions.OrderByDescending(effect => effect.Description.Emphasis).First();
                    var summary = text.Format("ui.hud.hit_effect." + group.Key, prominent.Description.Compact);
                    if (descriptions.Length > 1)
                        summary = text.Format("ui.hud.hit_effect.more", summary, descriptions.Length - 1);
                    var details = descriptions.Select(effect => text.Format("ui.hud.hit_effect.detail", effect.Source, effect.Target,
                        text.Format("ui.hud.hit_effect." + effect.Phase, effect.Description.Detail))).ToArray();
                    rows.Add(new("hit-effect-" + group.Key, summary,
                        Hint: text.Format("ui.hud.hit_effect.condition") + "\n" + string.Join("\n", details)));
                    rows.AddRange(details.Select((detail, index) => new TacticalHudRow($"hit-effect-detail:{group.Key}:{index}", detail)));
                }
                if (hitEffects.Count > 0)
                    rows.Add(new("hit-effect-condition", text.Format("ui.hud.hit_effect.condition")));
            }
            void Forecast(List<TacticalHudRow> rows)
            {
                bool Detail(TacticalHudRow row) => row.Key is "damage-type" or "mitigation" or "hit-effect-condition"
                    || row.Key.StartsWith("strike-mod:", StringComparison.Ordinal) || row.Key.StartsWith("counter-mod:", StringComparison.Ordinal)
                    || row.Key.StartsWith("hit-effect-detail:", StringComparison.Ordinal);
                Section("forecast", text.Format("ui.hud.forecast"), rows.Where(row => !Detail(row)));
                Section("forecast-details", text.Format("ui.hud.forecast_details"), rows.Where(Detail));
            }
            if (targetHit.Kind == TacticalHitKind.Object && plan.PrimaryStructure is { } structureForecast)
            {
                var structure = state["structures"]!.AsArray().OfType<JsonObject>()
                    .Single(value => S(value, "id") == structureForecast.Structure);
                var definition = Definition("structures", S(structure, "type"));
                var rows = new List<TacticalHudRow>
                {
                    new("exchange", $"{Name(selected)} → {contentText.Name(ContentTextKind.Structure, S(structure, "type"))}"),
                    new("strike", text.Format("ui.hud.strike", structureForecast.Damage, D(structure, "hp"), structureForecast.HpAfter),
                        Gauge: new(structureForecast.HpAfter, D(definition, "maxHp"), D(structure, "hp")))
                };
                AddCollateral(rows);
                if (structureForecast.Destroyed)
                    rows.Add(new("structure-destroyed", text.Format("ui.hud.structure_destroyed")));
                AddHitEffects(rows);
                Forecast(rows);
            }
            if (defender is not null)
            {
                if (plan.PrimaryUnit is { } exchange)
                {
                    var recipient = TacticalQueries.UnitById(state, exchange.DamageRecipient) ?? defender;
                    var rows = new List<TacticalHudRow>
                    {
                        new("attacker", Name(selected), UnitIcon: UnitIcon(selected)),
                        new("recipient", Name(recipient), UnitIcon: UnitIcon(recipient))
                    };
                    if (exchange.Interceptor is not null)
                        rows.Add(new("interceptor", text.Format("ui.hud.interception", Name(recipient))));
                    else if (exchange.Reaction is { } reaction)
                        rows.Add(new("reaction", text.Format("ui.hud.target_reaction", contentText.ReactionName(reaction.Stance))));
                    AddCollateral(rows);
                    if (plan.SupportAttack is { } support)
                        rows.Add(new("support", text.Format("ui.hud.support_damage", support.Damage.Damage)));
                    rows.Add(new("strike",
                        text.Format("ui.hud.strike", exchange.Strike.Damage, D(recipient, "hp"), exchange.RecipientHpAfter),
                        Gauge: new(exchange.RecipientHpAfter, D(Definition("units", S(recipient, "type")), "maxHp"), D(recipient, "hp")),
                        Impact: new(text.Format("ui.hud.exchange.primary"), Loss(exchange.Strike.Damage))
                        {
                            Reasons = StrikeReasons(exchange.Strike)
                        }));
                    rows.Add(new("counter",
                        text.Format("ui.hud.counter",
                            exchange.Counter is null ? text.Format("ui.hud.none") : F(exchange.Counter.Damage),
                            D(selected, "hp"),
                            exchange.AttackerHpAfter),
                        Gauge: new(exchange.AttackerHpAfter, D(Definition("units", S(selected, "type")), "maxHp"), D(selected, "hp")),
                        Impact: exchange.Counter is { } retaliation
                            ? new(text.Format("ui.hud.exchange.retaliation"), Loss(retaliation.Damage))
                            : new(text.Format("ui.hud.exchange.no_retaliation"), null)));
                    rows.Add(new("forecast-scope", text.Format("ui.hud.forecast_scope")));
                    AddHitEffects(rows);
                    rows.Add(new("damage-type",
                        text.Format("ui.hud.damage_chain",
                            contentText.Name(ContentTextKind.DamageType, exchange.Strike.DamageType),
                            contentText.Name(ContentTextKind.ArmorClass, S(Definition("units", S(recipient, "type")), "armorClass")))));
                    rows.AddRange(exchange.Strike.Modifiers.Select((modifier, index) => new TacticalHudRow($"strike-mod:{index}",
                        ModifierLabel(modifier))));
                    rows.Add(new("mitigation", text.Format("ui.hud.mitigation", Pct(exchange.Strike.Mitigation))));
                    if (exchange.RecipientDies)
                        rows.Add(new("recipient-dies", text.Format("ui.hud.recipient_dies")));
                    if (exchange.AttackerDies)
                        rows.Add(new("attacker-dies", text.Format("ui.hud.attacker_dies")));
                    if (exchange.Counter is { } counter)
                        rows.AddRange(counter.Modifiers.Select((modifier, index) => new TacticalHudRow($"counter-mod:{index}",
                            text.Format("ui.hud.counter_modifier", ModifierLabel(modifier)))));
                    Forecast(rows);
                }
            }
        }
        if (inspect is not null)
        {
            var definition = Definition("units", S(inspect, "type"));
            var weapons = definition["weapons"]!.AsArray().Select(id => Definition("weapons", EcmaJson.ReadString(id))).ToArray();
            var owner = state["players"]!.AsArray().OfType<JsonObject>().FirstOrDefault(player => N(player, "id") == N(inspect, "owner"));
            var rows = new List<TacticalHudRow>
            {
                new("owner",owner is null ? text.Format("ui.hud.neutral") : battleText.PlayerName(S(state,"levelId"), N(owner,"id"))),
                new("hp",text.Format("ui.hud.health", D(inspect,"hp"), D(definition,"maxHp")), Gauge:new(D(inspect,"hp"),D(definition,"maxHp"))),
                new("blurb",contentText.UnitBlurb(S(definition,"id"))),
                new("power",text.Format("ui.hud.power", Power(weapons))),
                new("defense",text.Format("ui.hud.defense", Pct(D(definition,"defense")))),
                new("movement",text.Format("ui.hud.movement", D(definition,"movement"))),
                new("range",text.Format("ui.hud.range", Range(weapons))),
                new("damage",
                    text.Format("ui.hud.damage",
                        string.Join(" / ",weapons.Select(value => contentText.Name(ContentTextKind.DamageType,S(value,"damageType"))).Distinct()))),
                new("armor",text.Format("ui.hud.armor", contentText.Name(ContentTextKind.ArmorClass,S(definition,"armorClass")))),
                new("movement-type",text.Format("ui.hud.movement_type", contentText.Name(ContentTextKind.MovementProfile,S(definition,"movementClass")))),
                new("value",text.Format("ui.hud.value", D(definition,"value"))) };
            if (B(state["rules"]!.AsObject(), "moraleEnabled"))
            {
                var morale = inspect["morale"]!.AsObject();
                rows.InsertRange(2, new[]
                {
                    new TacticalHudRow("morale", text.Format("ui.hud.morale", D(morale, "current"), D(morale, "maximum")),
                        Gauge: new(D(morale, "current"), D(morale, "maximum"))),
                    new("morale-rule", text.Format("ui.hud.morale_rule", Pct(D(morale, "resilience"))))
                });
            }
            if (!weapons.Any(value => B(value, "moveAndAttack")))
                rows.Add(new("stationary", text.Format("ui.hud.stationary_attack")));
            rows.Add(new("capture",
                definition["abilities"]!.AsArray().Any(id => EcmaJson.ReadString(id) == "capture") ? text.Format("ui.hud.can_capture") : text.Format("ui.hud.cannot_capture")));
            if (definition["abilities"]!.AsArray().Any(id => EcmaJson.ReadString(id) == "heal"))
                rows.Add(new("heal", text.Format("ui.hud.can_heal")));
            rows.Add(new("reaction", text.Format("ui.hud.reaction", contentText.ReactionName(S(inspect, "reaction")))));
            if (B(inspect, "done"))
                rows.Add(new("done", text.Format("ui.hud.acted")));
            foreach (var arm in weapons)
            {
                var id = S(arm, "id");
                var stock = Accounts("weapon", inspect, id);
                var cooldown = D(inspect["weaponState"]![id]!.AsObject(), "cooldownRemaining");
                var useCooldown = D(arm, "cooldown");
                var cooldownText = (useCooldown > 0 ? text.Format("ui.hud.weapon_cooldown_after_use", useCooldown) : "")
                    + (cooldown > 0 ? text.Format("ui.hud.weapon_cooldown", cooldown) : "");
                rows.Add(new($"weapon:{id}",
                    text.Format("ui.hud.weapon",
                        contentText.Name(ContentTextKind.Weapon, id),
                        contentText.Name(ContentTextKind.DamageType, S(arm, "damageType")),
                        D(arm, "power"),
                        Range(new[] { arm }),
                        stock.Length > 0 ? stock : text.Format("ui.hud.unlimited"),
                        cooldownText,
                        arm["resourceRequirements"]!.AsArray().Count > 0 ? text.Format("ui.hud.weapon_requirements",
                            Amounts(arm["resourceRequirements"])) : "",
                        arm["resourceCosts"]!.AsArray().Count > 0 ? text.Format("ui.hud.weapon_costs", Amounts(arm["resourceCosts"])) : ""),
                    Icon: "weapon:" + id));
                rows.Add(new($"weapon-area:{id}",
                    text.Format("ui.hud.weapon_area", contentText.WeaponAreaDescription(S(arm, "area")))));
            }
            var statuses = inspect["statuses"]!.AsArray().OfType<JsonObject>().ToArray();
            if (statuses.Length == 0)
                rows.Add(new("status:none", text.Format("ui.hud.no_status")));
            rows.AddRange(statuses.Select((status, index) => new TacticalHudRow($"status:{index}",
                text.Format("ui.hud.status",
                    contentText.Name(ContentTextKind.Status, S(status, "id")),
                    D(status, "remaining"),
                    D(status, "stacks") > 1 ? text.Format("ui.hud.status_stacks", D(status, "stacks")) : ""),
                Icon: "status:" + S(status, "id"))));
            var threshold = engine.Combat.Effects.NextRankThreshold(N(inspect, "rank"));
            rows.Add(new("rank",
                text.Format("ui.hud.rank",
                    text.Format(new[] { "ui.rank.recruit", "ui.rank.veteran", "ui.rank.elite" }[N(inspect, "rank")]),
                    threshold is { } next ? text.Format("ui.hud.rank_progress", D(inspect, "rankProgress"), next) : "")));
            rows.Add(new("facing", text.Format("ui.hud.facing", Facing(state, S(inspect, "facing")))));
            if (inspect["career"]?["current"] is { } careerId)
            {
                var id = EcmaJson.ReadString(careerId);
                var career = Definition("careers", id);
                rows.Add(new("career",
                    text.Format("ui.hud.career",
                        contentText.CareerName(S(career, "id")),
                        Number(inspect["career"]?["mastery"]?[id]),
                        D(career, "masteryThreshold"))));
            }
            if (inspect["formation"] is { } formationId)
            {
                var holds = engine.Progression.Formations.Active(state, inspect) is not null;
                rows.Add(new("formation",
                    text.Format("ui.hud.formation",
                        contentText.Name(ContentTextKind.Formation, EcmaJson.ReadString(formationId)),
                        holds ? "" : text.Format("ui.hud.formation_inactive"))));
            }
            var account = Accounts("unit", inspect);
            if (account.Length > 0)
                rows.Add(new("unit-resources", text.Format("ui.hud.unit_resources", account)));
            var commander = state["commanders"]!.AsArray().OfType<JsonObject>().FirstOrDefault(value => S(value, "id") == S(inspect, "commanderId"));
            if (commander is not null)
            {
                var leader = TacticalModifiers.CommanderUnit(state, commander);
                var commanderLabel = leader is null
                    ? text.Format("ui.hud.commander_absent")
                    : text.Format("ui.hud.commander", Name(leader), text.Format(
                        TacticalModifiers.ActiveCommanderFor(RuleGrid(state), state, inspect) is null
                            ? "ui.hud.commander_out_of_range"
                            : "ui.hud.commander_active"));
                rows.Add(new("commander", commanderLabel));
            }
            var inspectionState = B(inspect, "done") ? "ui.hud.acted"
                : selected is null || N(selected, "id") != N(inspect, "id") ? "ui.hud.unit_inspected"
                : selection.Kind is TacticalSelectionKind.Destination or TacticalSelectionKind.Target ? "ui.hud.unit_preview"
                : "ui.hud.unit_selected";
            rows.Insert(0, new("selection", text.Format(inspectionState == "ui.hud.unit_preview" ? "ui.hud.unit_preview_short" : inspectionState),
                Hint: text.Format(B(inspect, "done") ? "ui.hud.inspection_done" : inspectionState), Selected: selected is not null && N(selected, "id") == N(inspect, "id")));
            var summary = rows.Where(row => row.Key is "hp" or "selection");
            if (selected is null)
                summary = summary.Append(Pick("cancel", text.Format("ui.hud.cancel_shortcut"), TacticalHudIntentKind.Back));
            Section("unit", Name(inspect), summary);
            Section("unit-details", text.Format("ui.hud.unit_details"), rows.Where(row => row.Key is not ("hp" or "done" or "selection")));
            if (commandable is not null && N(commandable, "id") == N(inspect, "id"))
            {
                var id = N(commandable, "id");
                Section("stances",
                    text.Format("ui.hud.stances"),
                    engine.Combat.Forecasts.Reactions.All().Select(stance => Action($"reaction:{stance.Id}",
                        contentText.ReactionName(stance.Id),
                        new()
                        {
                            ["kind"] = "reaction",
                            ["unit"] = id,
                            ["stance"] = stance.Id
                        },
                        hint: contentText.ReactionHint(stance.Id),
                        active: S(commandable, "reaction") == stance.Id))
                    .Concat(RuleGrid(state).Directions.Select(direction => Action($"face:{direction.Id}",
                        Facing(state, direction.Id),
                        new()
                        {
                            ["kind"] = "face",
                            ["unit"] = id,
                            ["facing"] = direction.Id
                        },
                        active: S(commandable, "facing") == direction.Id))));
                Section("formations",
                    text.Format("ui.hud.formations"),
                    formations.Select(option => Action($"formation:{S(option.Formation, "id")}",
                        text.Format("ui.hud.formation_option",
                            contentText.Name(ContentTextKind.Formation, S(option.Formation, "id")),
                            option.Current ? text.Format("ui.hud.formation_clear") : ""),
                        new()
                        {
                            ["kind"] = "changeFormation",
                            ["unit"] = id,
                            ["formation"] = option.Current ? null : option.Formation["id"]!.DeepClone()
                        },
                    option.Reasons.Count > 0 ? refusals.DescribeMany(option.Reasons) : text.Format("ui.hud.formation_effect",
                        D(option.Formation, "attackMultiplier"),
                        Signed(D(option.Formation, "defenseDelta")),
                        Signed(D(option.Formation, "movementDelta"))),
                        option.Eligible || option.Current,
                        option.Current)));
                Section("carriers",
                    text.Format("ui.hud.embark"),
                    engine.Transport.CarrierOptions(state, commandable)
                        .Select(option => Action($"carrier:{option.Carrier["id"]}",
                            Name(option.Carrier),
                            new()
                            {
                                ["kind"] = "embark",
                                ["unit"] = id,
                                ["carrier"] = option.Carrier["id"]!.DeepClone()
                            },
                            option.Reasons.Count > 0 ? refusals.DescribeMany(option.Reasons) : text.Format("ui.hud.embark_hint"),
                            option.Eligible)));
                Section("passengers",
                    text.Format("ui.hud.disembark"),
                    engine.Transport.PassengerOptions(state, commandable)
                        .Select(option => Pick($"passenger:{option.Unit["id"]}",
                            Name(option.Unit),
                            TacticalHudIntentKind.Disembark,
                            unit: N(option.Unit, "id"),
                            hint: option.Spots.Count > 0 ? text.Format("ui.hud.disembark_spots",
                                option.Spots.Count) : text.Format("ui.hud.no_disembark_spot"),
                            enabled: option.Spots.Count > 0)));
                Section("careers",
                    text.Format("ui.hud.careers"),
                    engine.Progression.Careers.Options(state, commandable)
                        .Select(option => Action($"career:{S(option.Career, "id")}",
                            text.Format("ui.hud.career_option",
                                contentText.CareerName(S(option.Career, "id")),
                                D(option.Career, "tier"),
                                option.Mastered ? text.Format("ui.hud.career_mastered") : option.Unlocked ? text.Format("ui.hud.career_unlocked") : ""),
                            new()
                            {
                                ["kind"] = "changeCareer",
                                ["unit"] = id,
                                ["career"] = option.Career["id"]!.DeepClone()
                            },
                            option.Reasons.Count > 0
                                ? refusals.DescribeMany(option.Reasons)
                                : option.Mastered
                                    ? text.Format("ui.hud.career_mastered_hint")
                                    : option.Unlocked
                                        ? text.Format("ui.hud.career_unlocked_hint")
                                        : text.Format("ui.hud.career_eligible_hint"),
                            option.Eligible)));
            }
        }
        if (selection.Kind == TacticalSelectionKind.Recruit && selection.Destination is { } recruitAt)
            Section("recruit",
                text.Format("ui.hud.recruit"),
                new[] { new TacticalHudRow("accounts", Accounts("player", current)),
                    Pick("cancel",
                        text.Format("ui.common.close"),
                        TacticalHudIntentKind.Back) }.Concat(engine.Recruitment.Cards(state,
                        new(recruitAt.X, recruitAt.Y)).Select(card =>
            {
                var def = Definition("units", card.Unit);
                var weapons = def["weapons"]!.AsArray().Select(id => Definition("weapons", EcmaJson.ReadString(id))).ToArray();
                return Pick(card.Unit,
                    $"{contentText.UnitName(card.Unit)} · {Costs(card.Costs)}",
                    TacticalHudIntentKind.Recruit,
                    card.Unit,
                    hint: (card.Refusal is { } refusal ? refusals.Describe(refusal) + "\n" : "") + text.Format("ui.hud.recruit_hint",
                        Power(weapons),
                        D(def, "maxHp"),
                        D(def, "movement"),
                        Range(weapons),
                        contentText.UnitBlurb(card.Unit)),
                    enabled: card.Available) with
                {
                    UnitIcon = new(card.Unit, null, S(current, "color"))
                };
            })));
        var inspectionHit = selection.Kind is TacticalSelectionKind.Site or TacticalSelectionKind.Recruit or TacticalSelectionKind.Structure
            && selection.Destination is { } pinnedCell
                ? selection.InspectionKind == TacticalHitKind.Ground ? TacticalHit.Ground(pinnedCell) : TacticalHit.Object(pinnedCell)
                : cursorHit;
        var inspectionCell = inspectionHit?.Cell;
        List<TacticalHudRow> TileFacts(BoardCell cell, JsonObject terrain, int index) =>
        [
            new("coordinate", $"{cell.X}, {cell.Y}"),
            new("defense", text.Format("ui.hud.terrain_defense", Pct(D(terrain, "defense")))),
            new("elevation", text.Format("ui.hud.elevation", Number(state["map"]!["elevation"]![index]))),
            new("cover", Cover(S(terrain, "cover")))
        ];
        TacticalHudSection? landingTerrain = null;
        if (routeCaption && human && !busy && selection is { Kind: TacticalSelectionKind.Destination, Destination: { } at }
            && engine.Space.Board(state).Contains(new(at.X, at.Y)))
        {
            var index = engine.Space.Board(state).IndexOf(new(at.X, at.Y));
            var terrain = Definition("terrains", EcmaJson.ReadString(state["map"]!["tiles"]![index]));
            landingTerrain = new("landing-terrain", text.Format("ui.hud.terrain_landing",
                contentText.Name(ContentTextKind.Terrain, S(terrain, "id"))), TileFacts(at, terrain, index).AsReadOnly());
        }
        if (inspectionCell is { } tile && engine.Space.Board(state).Contains(new(tile.X, tile.Y)))
        {
            var structure = inspectionHit?.Kind == TacticalHitKind.Object
                ? state["structures"]!.AsArray().OfType<JsonObject>().FirstOrDefault(value => TacticalQueries.Position(value) == new Coord(tile.X, tile.Y))
                : null;
            if (structure is not null)
            {
                var def = Definition("structures", S(structure, "type"));
                var facts = new List<TacticalHudRow> { new("hp", $"{structure["hp"]} / {def["maxHp"]}", Gauge: new(D(structure, "hp"), D(def, "maxHp"))) };
                var holder = state["players"]!.AsArray().OfType<JsonObject>().FirstOrDefault(player => N(player, "id") == N(structure, "owner"));
                if (holder is not null)
                    facts.Add(new("owner", battleText.PlayerName(S(state, "levelId"), N(holder, "id"))));
                if (B(structure, "disabled"))
                    facts.Add(new("disabled", text.Format("ui.hud.disabled")));
                foreach (var (key,
                    label) in new[] { ("blocksMovement", text.Format("ui.hud.blocks_movement")),
                    ("blocksVision", text.Format("ui.hud.blocks_vision")),
                    ("repairable", text.Format("ui.hud.repairable")) })
                    if (B(def, key))
                        facts.Add(new(key, label));
                if (S(def, "cover") is "full" or "half")
                    facts.Add(new("cover", Cover(S(def, "cover"))));
                if (!B(def, "targetable"))
                    facts.Add(new("targetable", text.Format("ui.hud.untargetable")));
                if (selection.Kind == TacticalSelectionKind.Structure)
                    facts.Add(Pick("close", text.Format("ui.hud.cancel_shortcut"), TacticalHudIntentKind.Back));
                Section("structure", contentText.Name(ContentTextKind.Structure, S(def, "id")), facts);
            }
            var index = engine.Space.Board(state).IndexOf(new(tile.X, tile.Y));
            var terrain = Definition("terrains", EcmaJson.ReadString(state["map"]!["tiles"]![index]));
            var rows = TileFacts(tile, terrain, index);
            if (B(terrain, "capturable"))
            {
                var siteOwner = state["map"]!["owners"]![index]!.GetValue<int>();
                var holder = state["players"]!.AsArray().OfType<JsonObject>().FirstOrDefault(player => N(player, "id") == siteOwner);
                var facts = new List<TacticalHudRow>
                {
                    new("owner", text.Format("ui.hud.site.owner", holder is not null
                        ? battleText.PlayerName(S(state, "levelId"), N(holder, "id"))
                        : text.Format("ui.hud.neutral")))
                };
                var heal = new TacticalBattlefield(state, engine.Catalog).Cell(new(tile.X, tile.Y)).Heal;
                if (heal > 0)
                {
                    facts.Add(new("heal", text.Format("ui.hud.terrain_heal", heal)));
                    facts.Add(new("heal-use", B(state["rules"]!.AsObject(), "healOnOwnedBuilding")
                        ? text.Format("ui.hud.site.heal_use", text.Format(state["turnOrder"]!["activeUnit"] is null
                            ? "ui.hud.site.heal_timing_side" : "ui.hud.site.heal_timing_unit"))
                        : text.Format("ui.hud.site.heal_disabled")));
                }
                if (siteOwner == 0 || TacticalQueries.AreEnemies(state, Viewer(state), siteOwner))
                    facts.Add(new("capture-use", text.Format("ui.hud.site.capture_use")));
                var progress = Number(state["map"]!["captureProgress"]![index]);
                if (progress > 0)
                    facts.Add(new("capture-progress", text.Format("ui.hud.site.capture_progress", progress,
                        Number(state["rules"]!["captureThreshold"])), Gauge: new(progress, Number(state["rules"]!["captureThreshold"]))));
                facts.Add(new("recruit-use", text.Format(terrain["produces"]!.AsArray().Count == 0
                    ? "ui.hud.site.no_recruitment"
                    : GetTacticalQueries(stamp.Binding).CanOpenRecruitment(tile)
                        ? "ui.hud.site.recruit_use" : "ui.hud.site.recruit_unavailable")));
                if (selection.Kind == TacticalSelectionKind.Site)
                    facts.Add(Pick("close", text.Format("ui.hud.cancel_shortcut"), TacticalHudIntentKind.Back));
                Section("site", contentText.Name(ContentTextKind.Terrain, S(terrain, "id")), facts);
            }
            else if (D(terrain, "heal") != 0)
                rows.Add(new("heal", text.Format("ui.hud.terrain_heal", D(terrain, "heal"))));
            var grants = engine.Income.Site(state, new(tile.X, tile.Y)).Grants;
            if (grants.Count > 0)
                rows.Add(new("grants", text.Format("ui.hud.production", Costs(grants.Select(grant => new BattleResources.Cost(grant.Resource, grant.Value))))));
            var movementCosts = engine.Catalog.Definitions("movementProfiles")
                .Select(value => EcmaJson.Parse(value.GetRawText())!.AsObject())
                .Select(profile =>
                {
                    var profileId = S(profile, "id");
                    var profileName = contentText.Name(ContentTextKind.MovementProfile, profileId);
                    var cost = terrain["cost"]?[profileId]?.ToString() ?? "—";
                    return $"{profileName} {cost}";
                });
            rows.Add(new("movement-costs", string.Join(" · ", movementCosts)));
            Section("tile", B(terrain, "capturable") ? text.Format("ui.hud.site.terrain_details")
                : contentText.Name(ContentTextKind.Terrain, S(terrain, "id")), rows);
        }
        // Site use stays above long unit statistics, including when a selected unit stands on it.
        var siteSection = sections.FirstOrDefault(section => section.Key == "site");
        if (siteSection is not null)
        {
            sections.Remove(siteSection);
            var details = sections.FindIndex(section => section.Key is "unit" or "structure" or "tile");
            sections.Insert(details < 0 ? sections.Count : details, siteSection);
        }
        var canOpenRecruitment = human && selection.Kind == TacticalSelectionKind.Idle
            && CanOpenAnyRecruitment(stamp.Binding);
        var selectionHint = S(state, "phase") == "over"
            ? text.Format("ui.hud.battle_over")
            : !human ? text.Format("ui.hud.computer_thinking") : arrivalInstruction ?? SelectionHint(selection.Kind, canOpenRecruitment);
        if (human && !busy && routeCaption && arrivalInstruction is null && selection.Kind == TacticalSelectionKind.Destination)
        {
            var commandsHint = text.Format("ui.hud.route.commands");
            selectionHint = move is null ? commandsHint : text.Format("ui.hud.route.plan", move.Cost, move.Budget,
                move.HeightDifference switch
                {
                    > 0 => text.Format("ui.hud.route.up", move.HeightDifference),
                    < 0 => text.Format("ui.hud.route.down", -move.HeightDifference),
                    _ => text.Format("ui.hud.route.level"),
                }, commandsHint);
        }
        // The first turn teaches the available inputs. Mature play gives the
        // field back its space; an actionable idle recruitment hint still stays.
        if (routeCaption && human && !busy && selection.Kind == TacticalSelectionKind.Idle && !canOpenRecruitment
            && D(state, "turn") > 1)
            selectionHint = "";
        if (human && S(state, "phase") == "playing" && selection.Kind is TacticalSelectionKind.Target or TacticalSelectionKind.Tactic
            && selection.PreviewTarget is not null && (cursorHit is null
                || !selection.TargetSubjects.Any(subject => subject.Accepts(cursorHit))
                || cursorHit.Kind == TacticalHitKind.Unit && cursorUnit is null))
            selectionHint = text.Format("ui.hud.selection.preview_held");
        var party = state["units"]!.AsArray().OfType<JsonObject>()
            .Where(unit => N(unit, "owner") == N(objectivePlayer, "id") && visible.Contains(N(unit, "id")))
            .Select(unit => new TacticalHudPartyMember(N(unit,"id"), Name(unit), UnitIcon(unit),
                new(D(unit,"hp"), D(Definition("units", S(unit,"type")), "maxHp")),
                human && engine.Turns.MayAct(state,unit), selection.UnitId == N(unit,"id")
                    || selection.UnitId is null && inspect is not null && N(inspect,"id") == N(unit,"id"), human)).ToArray();
        var result = new TacticalHudProjection(
            stamp,
            selectionHint,
            System.Array.AsReadOnly(sections.ToArray()),
            inspect is null ? null : UnitIcon(inspect),
            busy,
            text.Format("ui.common.close") + "  Esc",
            inspect is not null ? TacticalHit.Unit(new(N(inspect, "x"), N(inspect, "y")), N(inspect, "id"))
                : inspectionCell is not null && sections.Any(section => section.Key is "site" or "structure")
                    ? inspectionHit : null,
            text.Format("ui.hud.dossier_reading_hint"), System.Array.AsReadOnly(party), landingTerrain);
        if (stamp.Revision != revision)
            throw new DomainInvariantException("Battle changed during HUD projection.");
        hudReadState = (stamp.Revision, state);
        return result;
    }

    private string SelectionHint(TacticalSelectionKind kind, bool canRecruit) => kind switch
    {
        TacticalSelectionKind.Idle => text.Format(canRecruit ? "ui.hud.selection.idle_recruit" : "ui.hud.selection.idle"),
        TacticalSelectionKind.Unit => text.Format("ui.hud.selection.unit"),
        TacticalSelectionKind.Destination => text.Format("ui.hud.selection.destination"),
        TacticalSelectionKind.Target => text.Format("ui.hud.selection.target"),
        TacticalSelectionKind.Deploying => text.Format("ui.hud.selection.deploying"),
        TacticalSelectionKind.DeploymentUnit => text.Format("ui.hud.selection.deployment_unit"),
        TacticalSelectionKind.Disembark => text.Format("ui.hud.selection.disembark"),
        TacticalSelectionKind.Tactic => text.Format("ui.hud.selection.tactic"),
        TacticalSelectionKind.Recruit => text.Format("ui.hud.selection.recruit"),
        TacticalSelectionKind.Site => text.Format("ui.hud.selection.site"),
        TacticalSelectionKind.Structure => text.Format("ui.hud.selection.structure"),
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    private JsonObject Definition(string family, string id) => engine.Catalog.Definition(family, id) is { } value
        ? EcmaJson.Parse(value.GetRawText())!.AsObject() : throw new DomainInvariantException($"Unknown {family} definition {id}.");
    private static string S(JsonObject value, string key) => value[key] is { } node ? EcmaJson.ReadString(node) : "";
    private static int N(JsonObject value, string key) => value[key]!.GetValue<int>();
    private static double D(JsonObject value, string key) => Number(value[key]);
    private static double Number(JsonNode? value) => value is null ? 0 : EcmaJson.ToElement(value).GetDouble();
    private static bool B(JsonObject value, string key) => value[key]?.GetValue<bool>() == true;
    private static string Loss(double damage) => damage > 0 ? "−" + F(damage) : F(damage);
    private static string F(double value) => EcmaJson.Stringify(JsonValue.Create(value));
    private static string Signed(double value) => (value >= 0 ? "+" : "") + F(value);
    private static string Pct(double value) => F(Math.Floor(value * 100 + 0.5)) + "%";
    private string Cover(string cover) => text.Format(cover == "full" ? "ui.hud.cover_full" : cover == "half" ? "ui.hud.cover_half" : "ui.hud.cover_none");
    private string Power(IReadOnlyList<JsonObject> weapons) => weapons.Count == 0
        ? text.Format("ui.hud.not_applicable") : F(weapons.Max(value => D(value, "power")));

    private string Range(IReadOnlyList<JsonObject> weapons)
    {
        if (weapons.Count == 0)
            return text.Format("ui.hud.not_applicable");
        var min = weapons.Min(value => D(value, "minRange"));
        var max = weapons.Max(value => D(value, "maxRange"));
        return min == max ? F(min) : $"{F(min)}-{F(max)}";
    }
    private string Facing(JsonObject state, string facing) => contentText.DirectionName(RuleGrid(state).Id, facing);
    private TacticalHudStrikeReason[] StrikeReasons(DamageBreakdown strike) =>
        strike.Modifiers.Select(modifier => (modifier.Id, Label: modifierText.ShortReason(modifier)))
            .Where(reason => reason.Label is not null)
            .DistinctBy(reason => reason.Id, StringComparer.Ordinal)
            .Take(2)
            .Select(reason => new TacticalHudStrikeReason(reason.Id, reason.Label!)).ToArray();

    private string ModifierLabel(CombatModifier modifier) => modifierText.Describe(modifier);
}
