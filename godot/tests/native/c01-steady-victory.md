# C01 river valley campaign witnesses

Start each route at the first story choice in a new river-valley campaign.
The field cleric starts at (5,14), one square east of the old deployment.
The opening and terminal hashes below include the C01 ferry oath triggers;
a change of a trigger is a change of battle state even if it never fires.

| Choice and approach | Campaign opening | Orders | Conclusion |
|---|---|---:|---|
| `steady-advance` | `1105c989` | 66 | Primary victory on turn 6, `f0d04722` |
| `rush-north-hill` | `f5849e51` | 57 | Primary victory on turn 5, `16d400e1` |
| `steady-advance`, lower deck | `1105c989` | 54 | Primary victory on turn 5, `558c2b2a` |
| `steady-advance`, ferry lit | `1105c989` | 54 | Primary victory on turn 5, `e8776f39` |

## One more step, two different roll calls

Send Elin to (9,15) on turn 1. On turn 2, stay on the deck at (10,15)
or stop on the east landing (11,15) while the vanguard archer is still
active. Movement through the landing is not a stop. Taking the light
does not award a special victory: his surrender counts as one neutralized
vanguard, and the central pass and remaining vanguards still matter.
The optional route is legal from either deployment; this paired witness uses
the same `steady-advance` opening for both sides of the comparison.

`C01MissionChecks` derives the second lower route from the first. At
zero-based index 15 it extends the path by one cell; 17 and 18 wait instead
of attacking a fighter who has left the field, and 33 starts from shore.
The harness checks legal dispatch, live AI decisions, the lamp and answer
signals, a save round-trip, the roll call, and entry into the next battle.
The two conclusions are examples, not an equivalence or balance proof.
Unlike a choice menu or a local UI toggle, the settled reply reads the
completed battle signals. Undo before settlement restores the active archer.

## Historical notes on earlier route changes

The rush witness keeps the first 41 original orders exactly. At order index
41, the newly corrected AI evaluates the actual recipient of an intercepted
attack rather than the protected target, and selects a different legal
order. The remainder was played through the live opponent and the existing
player-side planner (aggression .58), with every order legally dispatched.
The prior terminal hash `8d06a937` is preserved in Git history, not silently
relabeled. Torren survives the new simulated rush with 50/98 HP. The optional
support branch heals a wounded guard from 52 to 82 HP before the same final
capture victory; neither support nor the new route is mandatory for victory.

The C01-local defensive commander tactic replaces the previously inert
first-level removal-only order. Both current recorded action lists and live
enemy decisions remain identical; state hashes change because the commander
now carries the distinct opening tactic identity. The previous hashes
(`f728e892` / `f2104530`, `7d6d56d2` / `17754087`) remain in Git history.
At the second steady-route rally, a legal alternative spends the same two
command points protecting Laiya and Elin. The actual subsequent enemy attack
lands 54 direct damage; a detached same-state forecast without the status
predicts 65. That alternative also reaches the primary objective on turn 7;
it is a trade-off rather than a promise of better damage in every route.

The application mission harness checks midpoint save/reload and actual
second-battle entry separately from visual input and presentation. A
deterministic win is evidence of playability, not a claim about human
difficulty balance.


The third recorded route is an independently explored optional river approach, not a human telemetry sample. Elin makes two real move-and-wait orders, from the lower west road to (9,15), then across to (10,15) on round 2. All remaining player-side moves use the existing planner at aggression .58 and every enemy order is produced live. The replay checks the true crossing, all three persistent roster characters finish at full HP, the primary objective, midpoint save/reload, and normal continuation. The two earlier records are unchanged. This demonstrates legal route variety, not the superiority of a lower route.
