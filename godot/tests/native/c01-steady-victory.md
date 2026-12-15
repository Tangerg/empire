# C01 river valley campaign witnesses

The current records begin at the first story choice of a fresh river-valley campaign.
The field cleric now starts one square east at (5,14), away from the commander's
silhouette. Each recording removes the old (4,14) → (4,13) approach and starts
the same first cleric order at (5,14) → (5,13). The board topology, objectives,
number of orders and terminal hashes are unchanged by **this** deployment edit.
Other opening decisions can have different reach; these are witnesses, not an
equivalence proof for every possible command.

| Choice | Campaign opening | Orders | Conclusion |
|---|---|---:|---|
| `steady-advance` | `718d7ce6` | 66 | Primary victory on turn 6, `1f4984d7` |
| `rush-north-hill` | `6b1e5f20` | 57 | Primary victory on turn 5, `89d4567a` |
| `steady-advance` lower crossing | `718d7ce6` | 54 | Primary victory on turn 5, `4a633d0f` |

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
