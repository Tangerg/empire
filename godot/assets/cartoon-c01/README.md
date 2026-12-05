# C01 cartoon visual rebuild

Original AI-assisted concept and sprite art, produced for Empire on 2026-12-05 UTC.
These are independent RGBA environment illustrations, independent actor strips, a
repeatable grass ground texture, and a small authored earth-side material. The
concept image is an art target, not a screenshot and is never used as the battle
background. Connected-component extraction removes the chroma field from the
source sprite sheets. Torren, the blue archer and the field cleric now have twelve separately illustrated poses. Laiya has four separately illustrated poses; the remaining role action sets are separate work items. Other generic actor strips still use standing artwork with presentation-only body motion.

The scenario stays the canonical C01 36×30 board. `data/scenes/c01-01.json`
places props, `cartoon-c01-ground.json` selects the ground materials and illustration
paths, `cartoon-c01-actors.json` selects the battle actor appearances and portrait
framing, and `cartoon-c01-board-decorations.json` selects range art. None owns
movement, combat, objectives, map elevation, or campaign rules.

The current river occupies the playable map and is derived from canonical water and bridge cells. The renderer draws the same course in the scenery margin. Site art is derived from the canonical mounted tiles; other scenery uses independent authored props rather than a baked scene bitmap.

## First playable checkpoint

Godot 4.6.3 .NET, 1280×720 real X11/llvmpipe viewport; entered through
normal campaign staging. All 19 opening actors rendered. Selected Torren via
pointer, previewed a one-cell movement, executed Wait, then Undo. Native actor
traces record screen contact (320, 380) → (360, 380) → (320, 380), with the
same scene appearance ID and actor count. No runtime errors were observed in
that final capture sequence. Native C01 mission checks passed fourteen objective
contracts and both existing recorded routes (92 and 93 orders). No core or
canonical campaign-level data changed. Full presentation-suite, native Mac,
new action-pose art and comprehensive visual acceptance remain outstanding.

## Composition revision

After the user rejected the scattered first-pass placement, the scene replaces 191 scattered props with 79 intentionally grouped placements: a wooded frame, connected ridge rock masses, a central market district, an eastern outpost and a single southern grove. The playable C01 board remains unchanged. The decorative river uses a dedicated water texture clipped to an irregular bank ribbon; path intersections and clearings share an organic continuous surface. Cartoon elevation step is 20 presentation pixels while canonical state retains its original height values.

The revised composition was built in Godot 4.6.3 .NET and observed through the
same real campaign entry. At 1280×720 all 19 actors appeared; Torren's actual
selection, movement and Wait changed the captured contact from (320, 380) to
(360, 380), then Undo restored the opening contact. The water and terrain
textures persisted during the selected frame; no runtime error was logged.

The next material pass uses a dedicated hand-drawn earth path texture, broad
forest-floor color patches, and environment sprites sampled at their authored
2× logical density with linear filtering rather than shrinking full source
images by a second presentation scale. The original tactical layout remains
intact. The same normal native entry, 19 opening figures, select, Wait and Undo
were verified again at 1280×720.

## River valley revision

The former three-tier hillside map is replaced by a continuous river valley, three playable bridges, open western clearing, and a clustered eastern village. Gameplay and the market/vanguard objective remain unchanged. Canonical terrain owns crossing topology; a row-monotone shoreline projection and bridge deck derive from it. Both recorded first-command choices were regenerated from legal actions and live opponent decisions.

The latest native 1280×720 capture entered C01 through ordinary campaign
staging; all 19 actors were displayed. The western archer selected with the
pointer, previewed a three-cell path over the middle bridge, executed Wait
and then Undo (screen contact 480,348 → 600,348 → 480,348).
The newly illustrated horizontal bridge and textured bank follow the
canonical crossings. The .NET build passed with zero warnings and errors;
the mission harness passed all 14 objective contracts and both recorded
victories, including save/reload and C02 entry. The native display used
software OpenGL, with dummy audio due to the isolated desktop. This is an
intermediate art milestone; visual acceptance and further detailed polish
remain separate.

## Coherent village and riverbank pass

Original modular painted village and riverbank sheets replace eight existing
prop bodies and add four independent pieces. A continuous palisade with an
open gate, watchtower and grouped cottages now occupies the eastern village.
Mossy rocks, bank ledges, cattails, broad leaves, lilies and flowers frame the
river in deliberate clusters. All props are independent contact-anchored
sprites; the renderer's smoother river centerline retains exact bridge
centers derived from canonical terrain. Quiet teal water, shallow edge color,
irregular path edges and clearer aqua movement highlights improve readability.

The final desktop capture was made through ordinary C01 staging at 1280×720.
All 19 units remained present, including the enemy archer formerly obscured by
the palisade. The player's archer selected by pointer, moved across the middle
bridge and waited, then Undo restored the original contact
(480,348 → 600,348 → 480,348). The final .NET build and asset import passed;
14 objective contracts and both unchanged primary-victory hashes were
confirmed, and PresentationChecks passed the 16 scene resource/terrain
contracts. No canonical level, actor roster, combat or objective changed.


## Illustrated action and HUD pass

Three shared C01 character appearances (Torren, blue archer and field cleric)
each have twelve distinct, contact-registered frames, including breathing,
walking, preparation, release, recovery, hit, fallen and celebration poses.
The scoped scene actor manifest owns the new clip schedules; normal event
playback still owns the committed action, movement and impact. No changes to
gameplay or other campaign levels are required. Archer and cleric release at
320 ms in their action clips; Torren releases at 140 ms in the illustrated
slash pose. Actual pose intervals and per-frame ground contact are checked.

The scene HUD now stacks the compact objective and progress under the battle
header, leaving the village unobstructed. The shorter portrait and command
trays, pine-green surfaces and gold end-turn button retain the existing
native controls, keyboard focus, objective disclosure and revision-bound
intents. The default HUD remains unchanged. The compact header checks
passed 214 assertions across 960, 968 and 1180 pixel layouts.

In the actual 1280×720 native C01 gameplay, the archer selected, crossed the
middle bridge and attacked the vanguard. The final motion capture recorded
18 real rendered frames and distinct walk, prepare, draw, release, recovery
and idle indices; damage appeared after release. The new art is in the real
runtime, not a composed concept image. The other two new roles have verified
clip and resource contracts; a full native action walkthrough for those roles
and the remaining actor appearances is not yet claimed.
