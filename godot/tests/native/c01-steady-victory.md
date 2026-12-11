# C01 river valley campaign witnesses

These records enter the authored first command choice in a fresh campaign.
The current witnesses preserve the same authored mission and map. The steady
route is unchanged by the primary-recipient AI correction in December 2026.

| Choice | Campaign opening | Orders | Conclusion |
|---|---|---:|---|
| `steady-advance` | `f728e892` | 66 | Primary victory on turn 6, `f2104530` |
| `rush-north-hill` | `7d6d56d2` | 57 | Primary victory on turn 5, `17754087` |

The rush witness keeps the first 41 original orders exactly. At order index
41, the newly corrected AI evaluates the actual recipient of an intercepted
attack rather than the protected target, and selects a different legal
order. The remainder was played through the live opponent and the existing
player-side planner (aggression .58), with every order legally dispatched.
The prior terminal hash `8d06a937` is preserved in Git history, not silently
relabeled. Torren survives the new simulated rush with 50/98 HP. The optional
support branch heals a wounded guard from 52 to 82 HP before the same final
capture victory; neither support nor the new route is mandatory for victory.

The application mission harness checks midpoint save/reload and actual
second-battle entry separately from visual input and presentation. A
deterministic win is evidence of playability, not a claim about human
difficulty balance.
