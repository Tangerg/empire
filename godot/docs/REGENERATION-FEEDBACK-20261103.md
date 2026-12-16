# Owner-turn regeneration feedback

This records the recovery implementation at `9c0f0fc93`. The subsequent
[ordered displacement refinement](DISPLACEMENT-FEEDBACK-20261103.md) retains its
actual-amount and visibility contracts, but now leaves actors in event order
through turn announcements and places recovery at their current displayed
contacts. References below to the earlier settled-position repaint describe
that earlier implementation, not the current animation policy.

## Reproduction and scope

The unchanged C01-01 recorded action 99 is a human `endTurn`. Unit 12, a legion
shield guard, recovers from 73 to 93 HP. The canonical receipt contains
`regen(unit: 12, amount: 20)` and state advances from `4ac5e6b3` to `4ca73b55`.
Before this fix, the mounted native screen produced neither a recovery journal
entry nor a healing effect. The native regression failed on that exact omission,
after confirming the original command, ordered events and final state.

This batch adds localized recovery text and the existing green healing effect.
It does not change health, regeneration rate, cap, turn timing, commands, AI,
maps, artwork or save semantics. The display uses the emitted actual amount,
not the terrain's nominal rate or a difference between snapshots.

## Owners and visibility

- At this checkpoint, `BattleLifecycle.RefreshActor` called `UnitHealth.Heal`.
  [Actor refresh](../../docs/engine-capabilities.md#native-godot-actor-refresh)
  now performs the same transition and emits the positive actual amount.
  Presentation does not synthesize a `heal` event.
- `BattleEventText` formats the receipt; `BattleScreen` appends its description
  only through the existing ordered `EventPresented` path. Revision ownership
  prevents a later refresh from replaying the effect or journal entry.
- `BattleEventVisibility.UnitWasAndIsVisible` is the shared privacy rule for
  recovery prose and animation: the unit must be visible in both boundary
  snapshots. A null set means unrestricted visibility, while an empty set means
  no visible units. The context freezes the injected authoritative sets; playback
  also freezes after-visibility at entry and retains that same snapshot through
  animation, cancellation and final rendering.
- `GrayFlagSession` obtains visibility from the composed engine. No presentation
  code recreates vision ranges or fog rules. This change does not claim to
  redesign the visibility policy of every pre-existing event presenter.
- `BoardView` reuses `AnimateImpact` and the existing healing asset binding. It
  also requires an after-state unit and an actual drawn actor, so a unit removed
  by a later trigger cannot leave a recovery ghost. Coordinates mean the visible
  settled position, not a newly invented event-time position.

The conservative two-boundary policy is necessary because `turnStart` repaints
the settled state before later regeneration effects, and turn-start scenario
triggers may run after regeneration. A receipt does not carry event-by-event
visibility snapshots. Newly revealed or newly concealed units therefore receive
no recovery disclosure from this presenter.

Effects remain children of the existing presentation layer and use its bounded,
cancelable timeline. This preserves Godot's parent/child lifetime and explicit
dependency model rather than introducing a second animator or direct global log
writer. References: [Node lifecycle](https://docs.godotengine.org/en/stable/classes/class_node.html)
and [scene organization](https://docs.godotengine.org/en/stable/tutorials/best_practices/scene_organization.html).

## Regression boundaries

`RegenerationFeedbackChecks` is a required native aggregate scene. Its compact
fixtures store only legal recorded command prefixes and expected digests, not
duplicate content/state snapshots:

- C01-01 action 99: human keyboard end-turn, +20.
- C01-04 action 103: actual AI end-turn, two ordered recoveries of +15.
- C01-08 action 50: actual AI end-turn, capped recovery of +5.

The AI cases retain their real controllers and call the actual session's AI
step, asserting that it commits exactly the original recorded end-turn. They
are not relabeled as human actions or new whole-campaign AI routes.

Additional projection checks cover hidden/visible boundary combinations, null
versus empty visibility, caller mutations during an awaited turn announcement,
detached visibility sets, absent actors, cancellation,
reduced motion, repeated refresh and an unchanged full-health opening that emits
no regeneration event. An application-level negative reaches C01-08 action 63
through legal original commands and then **only enables fog**. The real session
keeps unit 13 hidden before and after its +20 event (`09bededd` → `04e52ed8`),
while suppressing recovery text/effects. This is an explicit fog-boundary fixture,
not a claim that the shipped no-fog campaign naturally has that visibility.

The old animation audit no longer lists regeneration as intentionally unhandled.
The historical presenter-key comparison retains exact ordered equality with one
explicit native regeneration addition; no blanket exclusion is introduced.

Focused verification passed: the complete regeneration native scene, including
the real hidden-session case and mutation-during-await guard; zero-warning builds;
and 141 objective/outcome/feedback assertions. Both the original missing-feedback
implementation and the borrowed-after-visibility implementation failed their
specific native regression guards before correction. In an isolated copy, making
the shared visibility predicate always true compiled successfully and failed the
new recovery visibility assertion; the product sources were never mutated by
that negative control.

The additional historical TypeScript feedback comparison could not start because
this environment has no installed `node_modules/vite-node/vite-node.mjs`. No new
tools or packages were installed. This is not a passing comparison; the current
required native aggregate does not depend on that historical oracle generator.

## Final verification record

Final code commit: `9c0f0fc931c045708e667b4e5bdf224f51b3ff17`.
All required stages of `tools/godot/verify-native.sh` completed, with one
explicit interruption rather than a claimed uninterrupted aggregate pass:

- The original invocation started at 2026-11-03 20:43:09 UTC. Source selection,
  formatting, metadata, four authored-map validators, both builds, the 13 core
  contracts, 141 objective/outcome assertions, 76 external catalog ownership
  assertions and editor import completed. The serial `set -e` script then
  entered `NarrativeChecks`.
- The environment restarted during that first native scene. Its partial output
  and the missing aggregate exit record were retained; they are not a scene or
  whole-run PASS.
- From 20:55:33 to 21:25:45 UTC, all 24 native scenes were run against the same
  unchanged source and binaries. The original `run_scene` body, arguments,
  isolated save namespaces, timeout and teardown-error checks were retained.
  Each scene has an explicit exit-zero record, including a complete rerun of
  `NarrativeChecks`; the segment driver also exited zero. No native error,
  leaked-resource, segmentation-fault or unhandled-exception gate was relaxed.
- The unchanged core completed 16 independent native AI levels, 3,425 legal
  actions and exact per-level save/replay round trips. These include losses and
  turn limits, not a claim of a carried-state campaign victory. This does not
  substitute for comparing a newly generated AI event stream with an older one.
- The directly affected older `AnimationChecks` also passed 182 assertions and
  normal shutdown. Builds had zero warnings/errors. Native diagnostics still
  include pre-existing authoring notices and repeated mouse-entry warnings in
  the UI test harness; no warning-free native run is claimed.

The source script SHA-256 remained
`2d9e032bf59a13805a3b9de841659f22d667baf0f2672b24115e8ea1ca4d5459`.
Before and after the recovered scene checks, the Core DLL SHA-256 was
`db00ea962cafb017db017fe59d30d29f2bbd3a680bfbab1d0d21e4fc576ac8fb`
and the application DLL SHA-256 was
`d9eca5206a21b59ae2702533e32614a2d890bc961a2b15a1f6b1d574666bbed8`.
The only later change is this verification record. Engine sources, authored maps
and artwork remain identical to the previously published `31e3c0d36` baseline.

A separate optional comparison against 16 old fixed replay streams was stopped
by the execution environment before its first level completed. Its isolated
verifier compiled, but no replay PASS or mismatch was established. It was not
retried after the denial. This and the unavailable historical TypeScript oracle
above are distinct from the completed current native replay/save gate.

Native headless resource, control and lifetime checks are not GPU visual or
export acceptance. No new tool or package was installed for this batch.

## C01 mission fixture refresh (2026-11-14)

C01 now uses the current steady route: 33 legal prefix commands, then the human end-turn. Unit 12 actually recovers 13 HP (capped by missing health), not a hard-coded terrain rate. The exact receipt, keyboard input, visibility, cancellation and lifetime assertions remain unchanged. C04 and C08 records are untouched. Historical measurements above describe their original revisions.
