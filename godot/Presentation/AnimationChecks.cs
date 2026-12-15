#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Empire.Core.Determinism;
using Godot;

namespace Empire.Presentation;

/// <summary>Native resource and controllable-clock contracts from the source board/presenters.</summary>
public partial class AnimationChecks : Node
{
    private readonly Control viewportFeedback = new()
    {
        Size = new Vector2(1180, 812),
        MouseFilter = Control.MouseFilterEnum.Ignore
    };
    private int assertions;
    private AssetCatalog assets = null!;
    private JsonObject initial = null!;
    private string initialBytes = "";
    private JsonObject level = null!;
    private JsonArray packs = null!;
    private long revision;

    public override async void _Ready()
    {
        AddChild(viewportFeedback);
        try
        {
            assets = AssetCatalog.Load();
            level = BattleTextChecks.OpeningLevel();
            packs = PresentationJson.Load<JsonArray>("res://data/content-packs.json");
            initial = new Empire.Core.Engine.BattleEngine(packs).CreateState(level);
            initialBytes = initial.ToJsonString();
            if (OS.GetCmdlineUserArgs().Contains("--only-unhandled-events"))
            {
                var fixture = HistoricalBoard();
                await CheckUnhandledAndVisibility(fixture);
                fixture.QueueFree();
                GD.Print($"Animation event admission checks passed: {assertions} assertions.");
                GetTree().Quit();
                return;
            }
            await CheckFacingPlayback();
            CheckActorClipDefinitions();
            CheckC01SceneActorArt();
            CheckReleaseDefinitions();
            await CheckTorrenThrustPlayback();
            await CheckGravekeeperCastPlayback();
            await CheckMirelleCastPlayback();
            await CheckArcherShotPlayback();
            await CheckTorrenIdlePlayback();
            await CheckArcherIdlePlayback();
            await CheckGravekeeperIdlePlayback();
            await CheckTorrenRecoilPlayback();
            await CheckArcherRecoilPlayback();
            await CheckGravekeeperRecoilPlayback();
            await CheckTorrenFallPlayback();
            await CheckArcherFallPlayback();
            await CheckGravekeeperFallPlayback();
            await CheckTorrenCelebrationPlayback();
            await CheckArcherCelebrationPlayback();
            CheckHealingDefinitions();
            await CheckClock();
            await CheckCelebrationClips();
            await CheckReactionClips();
            await CheckDeathPolicies();
            await CheckActivationDepthOwnership();
            await CheckActivationPlayback();
            await CheckActivationLegalReceipt();
            await CheckHealingLegalReceipt();
            await CheckRecordedDisplacement();
            CheckAssets();
            CheckTransitionOwnership();
            await CheckActorClipPlayback();
            await CheckIdleClipPlayback();
            await CheckMovementClipPlayback();
            await CheckReleasePlayback();
            await CheckHealingPlayback();
            // The following synthetic source-clock suite exercises the frozen historical actor roster.
            var board = HistoricalBoard();
            await CheckMovement(board);
            await CheckStrikeAndDeath(board);
            await CheckSourceLookupBoundaries(board);
            await CheckHealAndSpawn(board);
            await CheckAnnouncements(board);
            await CheckAnnouncementLifetime(board);
            await CheckUnhandledAndVisibility(board);
            await CheckCancellation(board);
            board.QueueFree();
            await CheckViewportAnnouncements();
            GD.Print($"Animation presentation checks passed: {assertions} assertions.");
            GetTree().Quit();
        }
        catch (Exception error) { GD.PushError(error.ToString()); GetTree().Quit(1); }
    }

    private BoardView HistoricalBoard()
    {
        level = HistoricalPaintedC01Fixture.Level;
        initial = new Empire.Core.Engine.BattleEngine(packs).CreateState(level);
        initialBytes = initial.ToJsonString();
        return NewBoard();
    }

    private void CheckC01SceneActorArt()
    {
        var scene = AuthoredScene.Load("res://data/scenes/c01-01.json");
        var catalog = AssetCatalog.Load(actorArtPath: scene.ActorArtPath);
        var torren = catalog.ResolveUnit("c01.swordsman", "campaign-torren");
        var roderick = catalog.ResolveUnit("c01.roderick", "roderick-reserve");
        var elin = catalog.ResolveUnit("c01.archer", "campaign-elin");
        Require(torren.ResourcePath != roderick.ResourcePath
            && torren.ResourcePath != catalog.ResolveUnit("c01.swordsman").ResourcePath
            && roderick.ResourcePath != catalog.ResolveUnit("c01.roderick").ResourcePath
            && elin.ResourcePath != catalog.ResolveUnit("c01.archer").ResourcePath
            && elin.ResourcePath != torren.ResourcePath && elin.ResourcePath != roderick.ResourcePath,
            "Named foot, mounted and archer roles resolve independent scene art without replacing generic appearances.");
        foreach (var asset in new[] { torren, roderick, elin })
        {
            var idle = catalog.CreateFrameTexture(asset, AssetCatalog.FrameIndex(asset, "idle"));
            Require(idle.Region.Size == new Vector2(128, 112)
                && Enumerable.Range(0, asset.FrameCount).All(index => asset.AnchorAt(index) == new Vector2(64, 102)),
                "Scene actor frames keep transparent board contact at the authored anchor.");
        }
        var slash = catalog.ResolveUnitClip("c01.swordsman", "attack", ActorClipUnit.Milliseconds, "campaign-torren");
        var mounted = catalog.ResolveUnitClip("c01.roderick", "attack", ActorClipUnit.Milliseconds, "roderick-reserve");
        var ranged = catalog.ResolveUnitClip("c01.archer", "attack", ActorClipUnit.Milliseconds, "campaign-elin");
        Require(torren.FrameOrder[slash.FrameAt(slash.RequireRelease())] == "attack-release"
            && torren.FrameOrder[slash.FrameAt(slash.RequireRelease() - 1)] == "attack-windup"
            && roderick.FrameOrder[mounted.FrameAt(mounted.RequireRelease())] == "attack-release"
            && elin.FrameOrder[ranged.FrameAt(ranged.RequireRelease())] == "attack-release"
            && elin.FrameOrder[ranged.FrameAt(ranged.RequireRelease() - 1)] == "attack-windup",
            "All three named scene actors release at their actual authored action poses.");
        var board = NewActorClipBoard(catalog);
        try
        {
            board.RenderState(initial);
            foreach (var actor in initial["units"]!.AsArray().OfType<JsonObject>())
            {
                var sprite = Actor(board, Int(actor, "id")).GetNode<Sprite2D>("AuthoredSprite");
                CheckClipShadow(sprite, CanvasItem.TextureFilterEnum.Nearest);
                var impact = catalog.ResolveUnitClip(actor["type"]!.GetValue<string>(), "hit",
                    ActorClipUnit.Milliseconds, actor["key"]!.GetValue<string>());
                Require(impact.Asset.FrameOrder[impact.FrameAt(0)] == "hit"
                    && impact.Asset.FrameOrder[impact.FrameAt(impact.Length / 2)] == "stagger"
                    && impact.Asset.FrameOrder[impact.FrameAt(impact.Length)] == "idle",
                    "The opening hit reaction must read as impact, recoil and recovery on every fielded unit.");
            }
        }
        finally
        {
            RemoveChild(board);
            board.Free();
        }
    }

    private BoardView NewBoard()
    {
        var board = new BoardView { AdvanceAnimationsAutomatically = false };
        AddChild(board);
        board.Configure(new(assets, EnvironmentCatalog.Load(), new Empire.Core.Geometry.Square4Grid(), new Empire.Core.State.ReadOnlyContent(PresentationJson.Load<JsonArray>("res://data/content-packs.json")), BoardPlane.Dimetric), level, HistoricalPaintedC01Fixture.Scene);
        board.ConfigureDynamicState();
        board.RenderState(initial);
        return board;
    }

    private void CheckAssets()
    {
        foreach (var n in Enumerable.Range(1, 8).Append(17))
        {
            var asset = assets.ResolveEffect($"C01-FX-{n:00}");
            Require(asset.FrameCount == 4 && asset.FrameOrder.Count == 0 && asset.FramesPerSecond == 12 && !asset.Loop,
                "Source FX use numeric four-frame strips at 12 fps without invented named roles");
            Require(asset.Anchor == new Vector2(16, 16) && asset.FrameWidth == 32 && asset.FrameHeight == 32
                && asset.PixelDensity == 2 && asset.BlendMode == "normal", "Source logical FX geometry and blend are preserved");
            var pixels = new HashSet<string>();
            for (var frame = 0; frame < 4; frame++)
            {
                var texture = assets.CreateFrameTexture(asset, frame);
                using var image = texture.GetImage();
                Require(texture.Region == new Rect2(frame * 64, 0, 64, 64) && image.GetUsedRect().HasArea(),
                    "Each FX frame is a nonempty correctly cropped original HD source");
                pixels.Add(Convert.ToBase64String(image.GetData()));
            }
            Require(pixels.Count == 4, "FX phases must be four different original pictures");
            Require(BoardView.StripFrame(asset, 0) == 0 && BoardView.StripFrame(asset, 84) == 1
                && BoardView.StripFrame(asset, 167) == 2 && BoardView.StripFrame(asset, 250) == 3
                && BoardView.StripFrame(asset, 600) == 3, "Nonlooping source strips hold their last frame");
            Require(BoardView.StripFrame(asset with
            {
                Loop = true
            }, 500) == 2,
                "Source loop metadata repeats numeric frames when explicitly enabled");
        }
        Require(assets.ResolveWeaponEffect("c01.border-blade")?.TopicId == "C01-FX-01"
            && assets.ResolveWeaponEffect("c01.gray-oath")?.TopicId == "C01-FX-06"
            && assets.ResolveWeaponEffect("c01.colossus-sweep")?.TopicId == "C01-FX-08", "Typed weapon bindings select original effect topics");
        Require(assets.ResolveWeaponEffect("mage_meteor") is null, "Weapons with no source binding receive no invented themed effect");
        Require(assets.ResolveHealEffect()?.TopicId == "C01-FX-17", "Heal topic is injected from the source presentation binding, not owned by the board");
        Throws(() => assets.ResolveEffect("C01-UNIT-SWORDSMAN"), "An actor topic cannot be used as an effect strip");

        var records = PresentationJson.Load<JsonObject>("res://data/selected-assets.json");
        var bindings = PresentationJson.Load<ArtBindings>("res://data/art-bindings.json");
        void Reject(Action<JsonObject> edit, string why)
        {
            var copy = (JsonObject)records.DeepClone();
            edit(copy);
            Throws(() => new AssetCatalog(JsonSerializer.Deserialize<AssetManifest>(copy.ToJsonString(),
                new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase })!, bindings), why);
        }
        JsonObject Record(JsonObject manifest, string topic) => manifest["assets"]!.AsArray().OfType<JsonObject>()
            .Single(value => value["topicId"]!.GetValue<string>() == topic && value["id"] is null);
        Reject(value => Record(value, "C01-UNIT-SWORDSMAN").Remove("frameOrder"), "Numeric FX support must not weaken actor role validation");
        Reject(value => Record(value, "C01-FX-01").Remove("anchor"), "FX cannot silently invent a centered pivot");
        Reject(value => Record(value, "C01-FX-01")["anchor"] = new JsonArray(32, 16), "FX pivot must be within, not on the far frame edge");
        Reject(value => Record(value, "C01-FX-01")["fps"] = 0, "Nonpositive FX frame rates must fail explicitly");
        Reject(value => Record(value, "C01-FX-01")["blendMode"] = "additive", "Unimplemented FX blend contracts must not silently become normal");
    }

    private async Task CheckClock()
    {
        var clock = new PresentationTimeline();
        var progress = -1.0;
        var tween = clock.TweenAsync(100, t => progress = t);
        clock.Advance(0.025);
        Require(progress == 0.25 && !tween.IsCompleted, "Timeline begins at its own play time");
        clock.Advance(0.075);
        Require(await tween && progress == 1 && clock.PendingCount == 0, "Timeline completes exactly once at its duration");
        var chained = new PresentationTimeline();
        var recovery = chained.TweenAsync(150, t => progress = t);
        var impactProgress = -1.0;
        async Task<bool> ReleasedImpact()
        {
            if (!await chained.WaitAsync(75))
                return false;
            return await chained.TweenAsync(420, t => impactProgress = t);
        }
        var impact = ReleasedImpact();
        chained.Advance(.285);
        Require(await recovery && progress == 1 && Math.Abs(impactProgress - .5) < 1e-9 && !impact.IsCompleted,
            "A coarse frame preserves release overshoot and independent source recovery on one timeline.");
        chained.Advance(.210);
        Require(await impact && impactProgress == 1 && chained.PendingCount == 0,
            "Chained impact completes at release plus duration, without adding frame-dependent latency.");
        var distant = new PresentationTimeline();
        var farRelease = distant.WaitAsync(1e20);
        distant.Advance(1e17);
        Require(await farRelease, "An admitted finite long interval can finish without overflowing.");
        Throws(() => distant.WaitAsync(420), "A following interval must advance representable time rather than vanish.");
        Require(distant.PendingCount == 0, "Refused unrepresentable intervals cannot leave a hanging waiter.");
        var a = clock.WaitAsync(20);
        var b = clock.WaitAsync(50);
        clock.Cancel();
        Require(!await a && !await b && clock.PendingCount == 0, "Cancellation must resolve every waiter, not leave an await hanging");
        Require(!await clock.WaitAsync(1), "Cancelled clocks cannot start another transition");
        var reduced = new PresentationTimeline { MotionEnabled = false };
        Require(await reduced.TweenAsync(100, t => progress = t) && progress == 1 && reduced.PendingCount == 0,
            "Reduced motion settles at the final value without a clock wait");
        var broken = new PresentationTimeline();
        var failed = broken.TweenAsync(10, _ => throw new InvalidOperationException("test step defect"));
        broken.Advance(0.010);
        try
        {
            await failed;
            throw new Exception("Step error was swallowed");
        }
        catch (InvalidOperationException error) { Require(error.Message == "test step defect", "Clock errors must reach the playback boundary"); }
    }

    private void CheckTransitionOwnership()
    {
        var doc = JsonDocument.Parse("{\"type\":\"gameOver\"}");
        var values = new List<JsonElement> { doc.RootElement };
        var visible = new HashSet<int> { 1, 2 };
        var transition = new BattlePresentationTransition(9, doc.RootElement, doc.RootElement, values, doc.RootElement, false, visible);
        values.Clear();
        visible.Clear();
        doc.Dispose();
        Require(transition.Events.Count == 1 && transition.BeforeVisibleUnitIds!.SetEquals(new[] { 1, 2 }),
            "Transition collections must not retain caller-owned mutable lists or sets");
        Require(transition.Before.GetProperty("type").GetString() == "gameOver" && transition.After.GetProperty("type").GetString() == "gameOver"
            && transition.Action.GetProperty("type").GetString() == "gameOver" && transition.Events[0].GetProperty("type").GetString() == "gameOver",
            "Every transition JsonElement remains valid after the caller disposes its JsonDocument");
        try
        {
            ((IList<JsonElement>)transition.Events).Clear();
            throw new Exception("Events remained mutable");
        }
        catch (NotSupportedException) { Require(transition.Events.Count == 1, "Downcasting cannot mutate the transition event list"); }
        Require(transition.BeforeVisibleUnitIds is not HashSet<int>, "Transition visibility is a frozen set, not a mutable set behind a read-only interface");
    }

    private async Task CheckMovement(BoardView board)
    {
        var before = Copy();
        var after = Copy();
        var unit = after["units"]![0]!.AsObject();
        var id = Int(unit, "id");
        var x = Int(unit, "x");
        var y = Int(unit, "y");
        unit["x"] = x + 2;
        unit["done"] = true;
        var path = new JsonArray(At(x, y), At(x + 1, y), At(x + 2, y));
        var action = new JsonObject { ["kind"] = "command", ["unit"] = id, ["path"] = path.DeepClone(), ["command"] = new JsonObject { ["ability"] = "wait" } };
        var transition = Transition(before, after, action, [new JsonObject { ["type"] = "move", ["unit"] = id, ["path"] = path }]);
        var input = transition.Before.GetRawText() + transition.After.GetRawText() + transition.Action.GetRawText();
        var task = board.PresentTransitionAsync(viewportFeedback, transition);
        var actor = Actor(board, id);
        Require(board.IsPresenting && Frame(actor) == 1, "Movement immediately selects source walk-a");
        await Tick(board, 0.040);
        Require(actor.Position.IsEqualApprox(board.Projection.Project(board.Projection.LogicalCellContact(new(x, y)).Lerp(board.Projection.LogicalCellContact(new(x + 1, y)), .25f))),
            "Human 160 ms cell advances linearly without lifting the support plane or shadow");
        await Tick(board, 0.040);
        Require(actor.Position.IsEqualApprox(board.Projection.Project(board.Projection.LogicalCellContact(new(x, y)).Lerp(board.Projection.LogicalCellContact(new(x + 1, y)), .5f))),
            "Equal intervals travel equal distances within a cell");
        await Tick(board, 0.100);
        Require(Frame(actor) == 3, "Second travelled cell selects the opposite support phase");
        Require(actor.Position.IsEqualApprox(board.Projection.Project(board.Projection.LogicalCellContact(new(x + 1, y)).Lerp(board.Projection.LogicalCellContact(new(x + 2, y)), .125f))),
            "Crossing a cell preserves elapsed overshoot rather than stopping at its boundary");
        await Tick(board, 0.141);
        Require(await task && !board.IsPresenting, "Move event must not replay the path a second time");
        Require(Actor(board, id).Position == board.Projection.CellContact(new(x + 2, y)), "Settled actor uses committed destination");
        Require(input == transition.Before.GetRawText() + transition.After.GetRawText() + transition.Action.GetRawText(), "Animation cannot mutate detached transition JSON");

        var ai = transition with
        {
            IsComputerAction = true
        };
        task = board.PresentTransitionAsync(viewportFeedback, ai);
        actor = Actor(board, id);
        await Tick(board, 0.055);
        Require(Mathf.IsEqualApprox(actor.Position.X, board.Projection.Project(board.Projection.LogicalCellContact(new(x, y)).Lerp(board.Projection.LogicalCellContact(new(x + 1, y)), .5f)).X), "AI uses 110 ms presentation cells without altering the committed path");
        board.CancelPresentation();
        Require(!await task && !board.IsPresenting && board.GetNodeOrNull("BattleEffects") is null,
            "Cancel removes temporary layers and resolves playback false");
        Require(Mathf.IsEqualApprox(Actor(board, id).Position.X, board.Projection.CellContact(new(x + 2, y)).X), "Mounted cancellation settles at committed state");
    }

    private async Task CheckStrikeAndDeath(BoardView board)
    {
        var before = Copy();
        var after = Copy();
        var attacker = before["units"]![0]!.AsObject();
        // This contract deliberately exercises the legacy static death policy.
        var target = before["units"]!.AsArray().OfType<JsonObject>()
            .Single(unit => unit["key"]?.GetValue<string>() == "south-sword");
        var death = assets.ResolveUnitClip("c01.swordsman", "death", ActorClipUnit.Milliseconds, "south-sword");
        Require(death.Length == 220 && death.RequireDeath().Mode == ActorDeathMode.DuringClip,
            "The legacy death fixture selects an explicit actor that retains the static policy.");
        var aid = Int(attacker, "id");
        var did = Int(target, "id");
        var at = board.Projection.CellCenter(new(Int(target, "x"), Int(target, "y")));
        var attack = Strike("attack", aid, did);
        var task = board.PresentTransitionAsync(viewportFeedback, Transition(before, after, IdleAction(), MainAttackScope(attacker, target, "c01.border-blade", attack)));
        var actor = Actor(board, aid);
        var origin = actor.Position;
        Require(Frame(actor) == 2, "Strike selects the declared source attack frame");
        await Tick(board, 0.075);
        var direction = (board.Projection.CellContact(new(Int(target, "x"), Int(target, "y")))
            - board.Projection.CellContact(new(Int(attacker, "x"), Int(attacker, "y")))).Normalized();
        Require(actor.Position.IsEqualApprox(origin + direction * 7), "Strike has source 150 ms sine lunge of seven pixels");
        var hit = board.GetNode<Node2D>("BattleEffects/Hit");
        Require(hit.Position == at && Frame(actor) == 2, "Impact starts at the explicit forward release while the actor still owns recovery.");
        Require(hit.GetNode<Label>("Number").Text == "-12", "Damage number comes directly from emitted damage");
        Require(hit.GetNodeOrNull<Node2D>("Pulse") is not null,
            "Damage retains a clock-owned expanding impact outline after the brief core flash.");
        var damageNumber = hit.GetNode<Label>("Number");
        Require(damageNumber.GetThemeFontSize("font_size") == 18 && damageNumber.Position.Y < -40,
            "Damage feedback is readable above the actor silhouette, not buried in its torso.");
        var pulse = hit.GetNode<Node2D>("Pulse");
        Require(pulse.Scale == Vector2.One * .5f && pulse.Modulate.A == 1,
            "The impact outline starts at the release boundary without its own timer.");
        var numberY = hit.GetNode<Label>("Number").Position.Y;
        await Tick(board, 0.076);
        Require(Frame(actor) == 0 && actor.Position == origin, "The actor returns idle/origin at its own clip end while impact continues.");
        await Tick(board, 0.134);
        Require(hit.GetNode<Sprite2D>("Strip").GetMeta("frame").AsInt32() == 2, "Hit plays original numeric FX frames at twelve fps");
        Require(Mathf.IsEqualApprox(hit.GetNode<Label>("Number").Position.Y, numberY - 7)
            && Mathf.IsEqualApprox(damageNumber.Modulate.A, 1), "Damage keeps its 14 px rise and remains opaque through the first half of impact.");
        Require(pulse.Scale.IsEqualApprox(Vector2.One) && Mathf.IsEqualApprox(pulse.Modulate.A, .5f),
            "Impact outline expands and fades on the same half-complete damage clock.");
        await Tick(board, .105);
        Require(Mathf.IsEqualApprox(damageNumber.Modulate.A, .75f),
            "Damage fades quadratically only after its readable hold, without extending impact lifetime.");
        await Tick(board, 0.106);
        Require(await task && board.GetNodeOrNull("BattleEffects") is null, "420 ms hit removes every transient node");

        foreach (var kind in new[] { "areaAttack", "partingShot", "counter", "supportAttack" })
        {
            var item = Strike(kind, aid, did);
            if (kind == "partingShot")
                item["at"] = At(1, 2);
            task = board.PresentTransitionAsync(viewportFeedback, Transition(before, after, IdleAction(), [item]));
            if (kind != "areaAttack")
                await Tick(board, 0.151);
            hit = board.GetNode<Node2D>("BattleEffects/Hit");
            Require(hit.Position == (kind == "partingShot" ? board.Projection.CellCenter(new(1, 2)) : at),
                $"{kind}: source impact target and area no-extra-wind-up contract");
            await Drain(board, task);
        }

        var removed = after["units"]!.AsArray().OfType<JsonObject>().Single(unit => Int(unit, "id") == did);
        after["units"]!.AsArray().Remove(removed);
        attack["killed"] = true;
        task = board.PresentTransitionAsync(viewportFeedback, Transition(before, after, IdleAction(), MainAttackScope(attacker, target, "c01.border-blade", attack,
            new JsonObject { ["type"] = "death", ["unit"] = did, ["at"] = At(Int(target, "x"), Int(target, "y")) })));
        Require(Actor(board, did) is not null, "Dead units retain only a before-state view ghost until departure playback");
        await Tick(board, 0.075);
        Require(board.GetNode<Node2D>("BattleEffects/Hit").Position == at, "Fatal hit lands on last-seen position despite absence from After");
        await Tick(board, 0.420);
        Require(board.GetNodeOrNull("BattleEffects/Hit") is null && Actor(board, did) is CanvasGroup && Actor(board, did).SelfModulate.A == 1,
            "Fatal hit has a forty-millisecond beat before death");
        await Tick(board, 0.040);
        await Tick(board, 0.110);
        var ghost = Actor(board, did);
        Require(ghost is CanvasGroup && Mathf.IsEqualApprox(ghost.SelfModulate.A, 0.5f) && Mathf.IsEqualApprox(ghost.Scale.X, 0.825f),
            "Death uses source 220 ms fade and 35 percent shrink");
        Require(Mathf.IsEqualApprox(ghost.Position.Y + ghost.Scale.Y * -15, board.Projection.CellContact(new(Int(target, "x"), Int(target, "y"))).Y - 15),
            "Death scaling preserves its screen-space billboard pivot above the projected foot");
        await Tick(board, 0.111);
        Require(await task && board.GetNodeOrNull($"CanonicalProjection/Unit_{did}") is null,
            "Death removes the ghost and final settled state has no dead actor");
    }

    private async Task CheckHealAndSpawn(BoardView board)
    {
        var before = Copy();
        var after = Copy();
        var target = before["units"]![0]!.AsObject();
        var id = Int(target, "id");
        var task = board.PresentTransitionAsync(viewportFeedback, Transition(before, after, IdleAction(),
            [new JsonObject { ["type"] = "heal", ["source"] = id, ["target"] = id, ["amount"] = 20 }]));
        Require(Frame(Actor(board, id)) == 2 && board.GetNodeOrNull("BattleEffects/Heal") is null,
            "Synthetic self-identity healing starts its explicit source action once; this is not a legal self-heal rule.");
        await Tick(board, .075);
        var heal = board.GetNode<Node2D>("BattleEffects/Heal");
        Require(heal.GetNode<Sprite2D>("Strip").GetMeta("topic_id").AsString() == "C01-FX-17"
            && heal.GetNode<Label>("Number").Text == "+20", "Heal uses the original source topic and emitted amount");
        var origin = heal.GetNode<Label>("Number").Position;
        await Tick(board, 0.250);
        Require(heal.GetNode<Label>("Number").Position == origin + new Vector2(0, -8), "Heal rises sixteen pixels over 500 ms");
        await Tick(board, 0.251);
        Require(await task, "Healing completes after the released 500 ms recipient effect and overlapping source recovery.");

        var spawned = (JsonObject)target.DeepClone();
        spawned["id"] = 1000;
        spawned["key"] = "animation-recruit";
        spawned["x"] = 1;
        spawned["y"] = 1;
        after["units"]!.AsArray().Add(spawned);
        var repaints = 0;
        void Repaint() => repaints++;
        board.PresentationRepaintRequested += Repaint;
        task = board.PresentTransitionAsync(viewportFeedback, Transition(before, after, IdleAction(),
            [new JsonObject { ["type"] = "recruit", ["unit"] = 1000, ["at"] = At(1, 1) }]));
        Require(repaints == 1 && board.ProjectionUnitCount == after["units"]!.AsArray().Count,
            "Recruit repaints committed board and requests header refresh before spawn animation");
        await Tick(board, 0.120);
        Require(Actor(board, 1000) is CanvasGroup && Mathf.IsEqualApprox(Actor(board, 1000).SelfModulate.A, 0.5f) && Mathf.IsEqualApprox(Actor(board, 1000).Scale.X, 0.8f),
            "Recruit uses source 240 ms alpha and 0.6-to-1 scale");
        await Tick(board, 0.121);
        Require(await task && Actor(board, 1000) is CanvasGroup && Actor(board, 1000).SelfModulate == Colors.White && Actor(board, 1000).Scale == Vector2.One,
            "Spawn finishes with canonical opacity and scale");
        board.PresentationRepaintRequested -= Repaint;
    }

    private async Task CheckSourceLookupBoundaries(BoardView board)
    {
        var before = Copy();
        var after = Copy();
        var attacker = before["units"]![0]!.AsObject();
        var target = before["units"]!.AsArray().Last()!.AsObject();
        var aid = Int(attacker, "id");
        var did = Int(target, "id");
        after["units"]!.AsArray().RemoveAt(0);
        var task = board.PresentTransitionAsync(viewportFeedback, Transition(before, after, IdleAction(), MainAttackScope(attacker, target, "c01.border-blade", Strike("attack", aid, did))));
        Require(board.GetNodeOrNull("BattleEffects/Hit") is null && Frame(Actor(board, aid)) == 2,
            "An attacker alive at this point in the receipt still winds up even if it dies later in the transaction.");
        await Tick(board, 0.151);
        Require(board.GetNodeOrNull("BattleEffects/Hit") is not null,
            "The original hit follows that attacker's wind-up before final settlement removes it.");
        await Drain(board, task);

        before = Copy();
        after = Copy();
        var structure = new JsonObject
        {
            ["id"] = "animation-node",
            ["type"] = "command_node",
            ["owner"] = 2,
            ["x"] = 1,
            ["y"] = 2,
            ["hp"] = 100,
            ["disabled"] = false
        };
        before["structures"]!.AsArray().Add(structure);
        var destroyed = (JsonObject)structure.DeepClone();
        destroyed["hp"] = 0;
        destroyed["disabled"] = true;
        after["structures"]!.AsArray().Add(destroyed);
        var impact = new JsonObject
        {
            ["type"] = "attackStructure",
            ["attacker"] = aid,
            ["structure"] = "animation-node",
            ["weapon"] = "c01.border-blade",
            ["damage"] = 100,
            ["destroyed"] = true
        };
        task = board.PresentTransitionAsync(viewportFeedback, Transition(before, after, IdleAction(), MainAttackScope(attacker, structure, "c01.border-blade", impact)));
        await Tick(board, 0.151);
        Require(board.GetNode<Node2D>("BattleEffects/Hit").Position == board.Projection.CellCenter(new(1, 2)),
            "Source destroyed structures remain in committed state and retain their impact coordinates");
        await Drain(board, task);

        after["structures"]!.AsArray().Clear();
        task = board.PresentTransitionAsync(viewportFeedback, Transition(before, after, IdleAction(), MainAttackScope(attacker, structure, "c01.border-blade", impact)));
        var actor = Actor(board, aid);
        var origin = actor.Position;
        await Tick(board, 0.075);
        Require(Frame(actor) == 2 && actor.Position.DistanceTo(origin) > 6.9f,
            "Explicit aim owns source motion even when a removed structure has no drawable impact target");
        await Tick(board, 0.076);
        Require(task.IsCompleted && await task && board.GetNodeOrNull("BattleEffects/Hit") is null,
            "Source absent-structure impact is skipped instead of fabricating an explosion");

        // A committed delayed cast already emits an ordinary attack; its marker
        // is not another hit or a second cast-start animation in the source.
        task = board.PresentTransitionAsync(viewportFeedback, Transition(Copy(), Copy(), IdleAction(), [
            new JsonObject { ["type"] = "castResolved", ["unit"] = aid, ["weapon"] = "c01.border-blade", ["at"] = At(Int(target, "x"), Int(target, "y")) },
            .. MainAttackScope(attacker, target, "c01.border-blade", Strike("attack", aid, did))]));
        Require(Frame(Actor(board, aid)) == 2 && board.GetNode<Node2D>("BattleEffects").GetChildCount() == 0,
            "castResolved does not produce a duplicate impact before the actual attack presenter");
        await Tick(board, 0.151);
        await Tick(board, 0.421);
        Require(task.IsCompleted && await task, "Delayed cast resolution takes exactly the ordinary strike-plus-hit sequence");
    }

    private async Task CheckAnnouncements(BoardView board)
    {
        var after = Copy();
        after["turn"] = 3;
        var repaints = 0;
        void Repaint() => repaints++;
        board.PresentationRepaintRequested += Repaint;
        var published = new List<int>();
        void Presented(BattlePresentationTransition _, int index) => published.Add(index);
        board.EventPresented += Presented;
        var task = board.PresentTransitionAsync(viewportFeedback, Transition(Copy(), after, IdleAction(),
            [new JsonObject { ["type"] = "turnStart", ["player"] = 1, ["turn"] = 3 }, new JsonObject { ["type"] = "gameOver", ["conclusion"] = Empire.Core.Lifecycle.BattleConclusion.LastTeamRemaining(1).ToJson() }]));
        Require(repaints == 1 && viewportFeedback.GetNode<Label>("ViewportEffects/TurnAnnouncement/Band/Number").Text == "Localized announcement",
            "Turn banner displays the supplied localized receipt text and repaints the header before appearing");
        await Tick(board, 0.2201);
        await Tick(board, 0.4201);
        Require(!task.IsCompleted && viewportFeedback.GetNodeOrNull("ViewportEffects/TurnAnnouncement") is not null, "Turn banner has source 220 ms entrance and 420 ms hold");
        await Tick(board, 0.2201);
        Require(!task.IsCompleted && viewportFeedback.GetNodeOrNull("ViewportEffects/TurnAnnouncement") is null, "Banner leaves in 220 ms before separate game-over beat");
        await Tick(board, 0.2201);
        Require(!task.IsCompleted && published.SequenceEqual(new[] { 0 }),
            "The original result beat cannot bypass the winning production cohort.");
        await Tick(board, 0.680);
        Require(!task.IsCompleted && board.IsPresenting && published.SequenceEqual(new[] { 0 }),
            "Torren's 900 ms salute endpoint cannot release gameOver while winning archers still cheer.");
        await Tick(board, 0.060);
        Require(task.IsCompleted && await task && !board.IsPresenting && published.SequenceEqual(new[] { 0, 1 }),
            "The full winning cohort completes its 960 ms cheer before the caller may show the result modal.");
        await Tick(board, 1);
        Require(published.SequenceEqual(new[] { 0, 1 }), "Later ticks cannot republish the completed announcement or gameOver.");
        board.EventPresented -= Presented;
        board.PresentationRepaintRequested -= Repaint;
    }

    private async Task CheckUnhandledAndVisibility(BoardView board)
    {
        var before = Copy();
        var after = Copy();
        var unit = before["units"]![0]!.AsObject();
        var id = Int(unit, "id");
        var kinds = new[] { "move", "castBegan", "castResolved", "castCancelled",
            "unitWithdrawn", "unitEmbarked", "unitDisembarked", "unitRouted", "unitSurrendered", "unitSpawned", "unitRevived", "structureDamaged", "structureDestroyed", "structureRepaired", "structureDisabled", "structureEnabled" };
        foreach (var kind in kinds)
        {
            var task = board.PresentTransitionAsync(viewportFeedback, Transition(before, after, IdleAction(), [new JsonObject { ["type"] = kind }]));
            Require(task.IsCompleted && await task && !board.IsPresenting && board.GetNodeOrNull("BattleEffects") is null,
                $"Source-unhandled {kind} must not invent a visual event or delay");
        }
        var defender = before["units"]!.AsArray().Last()!.AsObject();
        var did = Int(defender, "id");
        var hidden = Transition(before, after, IdleAction(), [Strike("attack", id, did)], new HashSet<int> { id });
        var hiddenTask = board.PresentTransitionAsync(viewportFeedback, hidden, new HashSet<int> { id });
        Require(hiddenTask.IsCompleted && await hiddenTask && board.RenderedUnitCount == 1,
            "Before visibility gates impact positions and ghosts without new rule-side visibility inference");
        board.AnimationsEnabled = false;
        var reduced = board.PresentTransitionAsync(viewportFeedback, Transition(before, after, IdleAction(), [Strike("attack", id, did)]));
        Require(reduced.IsCompleted && await reduced && board.GetNodeOrNull("BattleEffects") is null,
            "Reduced-motion playback settles synchronously without residual effects");
        board.AnimationsEnabled = true;
    }

    private async Task CheckCancellation(BoardView board)
    {
        var before = Copy();
        var after = Copy();
        var aid = Int(before["units"]![0]!.AsObject(), "id");
        var did = Int(before["units"]!.AsArray().Last()!.AsObject(), "id");
        after["units"]!.AsArray().RemoveAt(after["units"]!.AsArray().Count - 1);
        var attack = Strike("attack", aid, did);
        attack["killed"] = true;
        var fatal = Transition(before, after, IdleAction(), MainAttackScope(before["units"]![0]!.AsObject(),
            before["units"]!.AsArray().Last()!.AsObject(), "c01.border-blade", attack,
            new JsonObject { ["type"] = "death", ["unit"] = did, ["at"] = At(0, 0) }));
        var interrupted = board.PresentTransitionAsync(viewportFeedback, fatal);
        await Tick(board, 0.151);
        Require(board.GetNodeOrNull("BattleEffects/Hit") is not null, "Cancellation fixture interrupts a live FX strip");
        board.CancelPresentation();
        Require(!await interrupted && board.GetNodeOrNull("BattleEffects") is null
            && board.GetNodeOrNull($"CanonicalProjection/Unit_{did}") is null,
            "Cancelling mid-impact removes FX and ghost while leaving the committed death settled");
        interrupted = board.PresentTransitionAsync(viewportFeedback, fatal);
        await Tick(board, 0.151);
        await Tick(board, 0.421);
        await Tick(board, 0.041);
        await Tick(board, 0.05);
        board.CancelPresentation();
        Require(!await interrupted && board.GetNodeOrNull($"CanonicalProjection/Unit_{did}") is null,
            "Cancelling a partial death cannot leave a stale death actor");

        var transition = Transition(Copy(), Copy(), IdleAction(), [new JsonObject { ["type"] = "gameOver", ["conclusion"] = Empire.Core.Lifecycle.BattleConclusion.LastTeamRemaining(1).ToJson() }]);
        var first = board.PresentTransitionAsync(viewportFeedback, transition);
        Require(!board.GetNode<Node2D>("CanonicalProjection/OccludedUnitCues").Visible, "Occlusion cues are suppressed throughout committed animation, not left at stale pre-move positions");
        try
        {
            await board.PresentTransitionAsync(viewportFeedback, transition);
            throw new Exception("Concurrent playback accepted");
        }
        catch (InvalidOperationException) { Require(board.IsPresenting, "A second presentation cannot replace the active sequence"); }
        board.CancelPresentation();
        Require(!await first, "Explicit cancellation resolves the active presentation");
        Require(board.GetNode<Node2D>("CanonicalProjection/OccludedUnitCues").Visible, "Cancellation rebuilds settled cue projection from committed state");
        var second = board.PresentTransitionAsync(viewportFeedback, transition);
        RemoveChild(board);
        Require(!await second && !board.IsPresenting, "ExitTree cancels without waiting for another process frame");
        AddChild(board);
        board.Configure(new(assets, EnvironmentCatalog.Load(), new Empire.Core.Geometry.Square4Grid(), new Empire.Core.State.ReadOnlyContent(PresentationJson.Load<JsonArray>("res://data/content-packs.json")), BoardPlane.Dimetric), level, HistoricalPaintedC01Fixture.Scene);
        board.ConfigureDynamicState();
        var published = new List<int>();
        void Presented(BattlePresentationTransition _, int index) => published.Add(index);
        board.EventPresented += Presented;
        var reattached = board.PresentTransitionAsync(viewportFeedback, transition);
        Require(board.IsPresenting && !reattached.IsCompleted, "Explicit reattach and reconfigure restores the presentation lifecycle");
        await Tick(board, 0.220);
        Require(!reattached.IsCompleted && board.IsPresenting && published.Count == 0,
            "Reattached production winners retain the celebration gate after the original 220 ms result beat.");
        await Tick(board, 0.680);
        Require(!reattached.IsCompleted && board.IsPresenting && published.Count == 0,
            "Reattached Torren's 900 ms endpoint cannot bypass the winning archers' longer cheer.");
        await Tick(board, 0.059999);
        Require(!reattached.IsCompleted && published.Count == 0,
            "The remounted cohort retains gameOver through the archer's last half-open interval.");
        await Tick(board, 0.000001);
        Require(reattached.IsCompleted && await reattached && !board.IsPresenting && published.SequenceEqual(new[] { 0 }),
            "Reattached board settles the winning production cohort at 960 ms and publishes gameOver exactly once.");
        await Tick(board, 1);
        Require(published.SequenceEqual(new[] { 0 }), "Retired and completed remount callbacks cannot republish gameOver.");
        board.EventPresented -= Presented;
        Require(initial.ToJsonString() == initialBytes,
            "All presentation tests leave original canonical fixture data unchanged");
    }

    private BattlePresentationTransition Transition(JsonObject before, JsonObject after, JsonObject action, IReadOnlyList<JsonObject> events,
        IReadOnlySet<int>? visible = null) =>
        new(++revision, EcmaJson.ToElement(before), EcmaJson.ToElement(action), events.Select(EcmaJson.ToElement).ToArray(), EcmaJson.ToElement(after), false, visible, events.Select(_ => "Localized announcement").ToArray());
    private async Task Tick(BoardView board, double seconds)
    {
        board.AdvancePresentation(seconds);
        await Task.Yield();
    }
    private async Task Drain(BoardView board, Task<bool> task)
    {
        for (var index = 0; !task.IsCompleted && index < 20; index++)
            await Tick(board, 1);
        Require(task.IsCompleted && await task, "Playback must reach its final state under a bounded deterministic clock");
    }
    private JsonObject Copy() => (JsonObject)initial.DeepClone();
    private static JsonObject[] MainAttackScope(JsonObject actor, JsonObject aimed, string weapon, params JsonObject[] body) =>
    [
        new JsonObject
        {
            ["type"] = "attackActivated", ["attacker"] = Int(actor, "id"), ["weapon"] = weapon,
            ["from"] = At(Int(actor, "x"), Int(actor, "y")), ["at"] = At(Int(aimed, "x"), Int(aimed, "y"))
        },
        .. body,
        new JsonObject { ["type"] = "attackCompleted", ["attacker"] = Int(actor, "id"), ["weapon"] = weapon }
    ];
    private static JsonObject At(int x, int y) => new() { ["x"] = x, ["y"] = y };
    private static JsonObject IdleAction() => new() { ["kind"] = "endTurn" };
    private static JsonObject Strike(string kind, int attacker, int defender) => new()
    {
        ["type"] = kind,
        ["attacker"] = attacker,
        ["defender"] = defender,
        ["weapon"] = "c01.border-blade",
        ["damage"] = 12,
        ["killed"] = false
    };
    private static int Int(JsonObject value, string key) => value[key]!.GetValue<int>();
    private static Node2D Actor(BoardView board, int id) => board.GetNode<Node2D>($"CanonicalProjection/Unit_{id}");
    private static int Frame(Node2D actor) => actor.GetNode<Sprite2D>("AuthoredSprite").GetMeta("frame").AsInt32();
    private void Require(bool condition, string message)
    {
        assertions++;
        if (!condition)
            throw new InvalidOperationException(message);
    }
    private void Throws(Action action, string message)
    {
        try
        {
            action();
        }
        catch (InvalidOperationException) { assertions++; return; }
        throw new InvalidOperationException(message);
    }
}
